use anyhow::{Context, Result, bail, ensure};
use rusty_dock_engine::{
    desk::{self, Change, Desk, Difference, Snapshot},
    native,
    platform::Desktop,
    restore::{self, Machine, Scan},
};
use serde_json::{Value, json};
use std::{collections::BTreeSet, fs, os::windows::fs::OpenOptionsExt, path::Path};

#[derive(Default)]
pub struct Engine {
    session: Option<fs::File>,
    saved: Vec<Snapshot>,
    point: Option<Desk>,
    storage_issue: Option<String>,
    live: Option<Scan>,
    events: Vec<String>,
    messages: Vec<String>,
    plan: Option<(bool, Vec<Difference>)>,
    version: u64,
    theme: String,
}

fn name(request: &Value) -> Result<&str> {
    let name = request["name"]
        .as_str()
        .context("Name the snapshot.")?
        .trim();
    ensure!(
        !name.is_empty() && name.chars().count() <= 60 && !name.contains(char::is_control),
        "Use 1–60 characters on one line."
    );
    Ok(name)
}

fn selected(plan: &[Difference], ids: Vec<usize>) -> Result<Vec<Change>> {
    let mut seen = BTreeSet::new();
    ensure!(!ids.is_empty(), "Choose at least one change.");
    ids.into_iter()
        .map(|i| {
            ensure!(seen.insert(i), "Duplicate selection.");
            plan.get(i)
                .and_then(|d| d.action.clone())
                .context("Select only changes from this review.")
        })
        .collect()
}

fn inventory(d: &Desk) -> Value {
    let mut rows = vec![];
    for (i, m) in d.displays.iter().enumerate() {
        rows.push(
            json!({"group":"Displays","name":format!("Display {} · {}",i+1,m.name),
            "detail":m.label(),"id":m.id}),
        );
    }
    for w in &d.windows {
        rows.push(json!({"group":"Windows","name":w.title,
            "detail":format!("{} · {}",w.app(),w.position(d)),"id":w.path}));
    }
    for a in d.audio.iter().flatten() {
        rows.push(json!({"group":"Sound","name":a.name,"detail":a.status(),"id":a.id}));
    }
    for p in d.devices.iter().flatten() {
        rows.push(json!({"group":"Peripherals","name":p.name,"detail":p.class,"id":p.id}));
    }
    json!({"time":d.time,"displays":d.displays,"rows":rows,
        "audioKnown":d.audio.is_some(),"devicesKnown":d.devices.is_some()})
}

fn differences(rows: &[Difference]) -> Vec<Value> {
    rows.iter().enumerate().map(|(i,d)|{
        let increase=matches!(&d.action,Some(Change::Level{before,value}) if before.level.is_some_and(|level| *value>level));
        json!({"id":i,"label":d.label,"detail":d.detail,"enabled":d.action.is_some(),
            "audio":matches!(&d.action,Some(Change::Level{..})), "selected":d.selected,"increase":increase})
    }).collect()
}

impl Engine {
    fn load(&mut self, dir: &Path) {
        self.storage_issue = None;
        self.saved = restore::library(dir).unwrap_or_else(|e| {
            self.storage_issue = Some(format!("Saved desks are read-only: {e:#}"));
            Vec::new()
        });
        self.point = restore::recovery(dir).unwrap_or_else(|e| {
            self.storage_issue = Some(format!("Recovery is read-only: {e:#}"));
            None
        });
        self.theme = fs::read_to_string(dir.join("appearance.txt"))
            .ok()
            .filter(|s| matches!(s.as_str(), "Light" | "Dark"))
            .unwrap_or_else(|| "System".into());
    }

    fn check_disk(&self, dir: &Path) -> Result<()> {
        if let Some(error) = &self.storage_issue {
            bail!("{error}");
        }
        ensure!(
            serde_json::to_vec(&restore::library(dir)?)? == serde_json::to_vec(&self.saved)?
                && restore::recovery(dir)? == self.point,
            "Another Dock window changed the saved records. Reload or rescan before editing."
        );
        Ok(())
    }

    fn update(&mut self, scan: Option<Scan>) {
        if let (Some(previous), Some(now)) = (&self.live, &scan) {
            for event in desk::connections(&previous.desk, &now.desk, &self.saved) {
                self.events
                    .insert(0, format!("{} · {event}", now.desk.time));
            }
            self.events.truncate(24);
        }
        self.live = scan;
        self.plan = None;
        self.version += 1;
    }

    fn summary(&self) -> Value {
        let saved:Vec<_> = self.saved.iter().map(|s| {
            let counts = self.live.as_ref().map(|l|s.desk.presence(&l.desk));
            json!({"name":s.name,"time":s.desk.time,"counts":counts,"windows":s.desk.windows.len()})
        }).collect();
        json!({"version":self.version,"saved":saved,"issue":self.storage_issue,"events":self.events,"theme":self.theme,
            "messages":self.messages,"point":self.point.as_ref().map(|p| &p.time),
            "live":self.live.as_ref().map(|s|inventory(&s.desk)),
            "warnings":self.live.as_ref().map(|s|&s.warnings).cloned().unwrap_or_default()})
    }

    fn review(&mut self, r: &Value) -> Result<Value> {
        ensure!(
            r["version"].as_u64() == Some(self.version),
            "This reading changed. Review again."
        );
        let prepare = r["op"] == "review";
        self.plan = None;
        let live = &self
            .live
            .as_ref()
            .context("Scan the desk before comparing.")?
            .desk;
        let undo = r["undo"] == true;
        let saved = if undo {
            self.point
                .as_ref()
                .context("No restore point is available.")?
        } else {
            let name = name(r)?;
            &self
                .saved
                .iter()
                .find(|s| s.name == name)
                .context("Choose a saved desk.")?
                .desk
        };
        let fallback = r["fallback"].as_str();
        ensure!(
            fallback.is_none_or(|id| live.display(id).is_some()),
            "Choose a connected display."
        );
        let rows = desk::differences(saved, live, fallback, undo);
        let details = differences(&rows);
        let fallback_needed = saved
            .displays
            .iter()
            .any(|d| !d.identified() || live.display(&d.id).is_none());
        let screens = json!(saved.displays);
        if prepare {
            self.plan = Some((undo, rows));
            self.version += 1;
        }
        Ok(
            json!({"version":self.version,"rows":details,"fallbackNeeded":fallback_needed,"displays":screens}),
        )
    }

    pub fn handle(&mut self, r: &Value) -> Result<Value> {
        let op = r["op"].as_str().context("Select a Dock command.")?;
        if matches!(op, "review" | "compare") {
            return self.review(r);
        }
        let dir = crate::data_dir()?;
        if self.session.is_none() {
            self.session = Some(
                fs::OpenOptions::new()
                    .write(true)
                    .create(true)
                    .truncate(false)
                    .share_mode(0)
                    .open(dir.join("session.lock"))
                    .context("Cannot open the Dock profile. Close any other Dock preview first.")?,
            );
        }
        if op == "theme" {
            let theme = r["theme"].as_str().context("Choose an appearance.")?;
            ensure!(
                matches!(theme, "System" | "Dark" | "Light"),
                "Choose an appearance."
            );
            rusty_dock_engine::save(&dir.join("appearance.txt"), theme)?;
            self.theme = theme.into();
            return Ok(Value::Null);
        }
        if matches!(op, "load" | "scan") {
            self.plan = None;
            let scan = if op == "scan" {
                native::exclude(serde_json::from_value(r["host"].clone())?);
                Some(Desktop.scan()?)
            } else {
                None
            };
            self.load(&dir);
            if let Some(scan) = scan {
                self.update(Some(scan));
                self.messages.clear();
            } else {
                self.version += 1;
            }
            return Ok(self.summary());
        }
        if op == "dismiss" {
            self.messages.clear();
            return Ok(Value::Null);
        }
        ensure!(
            r["version"].as_u64() == Some(self.version),
            "This reading changed. Review again."
        );
        self.check_disk(&dir)?;
        match op {
            "save" | "remove" => {
                let name = name(r)?;
                let mut next = self.saved.clone();
                let current = next
                    .iter()
                    .position(|s| s.name.to_lowercase() == name.to_lowercase());
                if op == "save" {
                    let desk = self
                        .live
                        .as_ref()
                        .context("Scan your desk first.")?
                        .desk
                        .clone();
                    let item = Snapshot {
                        name: name.to_owned(),
                        desk,
                    };
                    if let Some(index) = current {
                        ensure!(r["replace"] == true, "Confirm replacement first.");
                        next[index] = item;
                    } else {
                        next.push(item);
                    }
                } else {
                    next.remove(current.context("Snapshot no longer exists.")?);
                }
                restore::save(&dir.join(restore::LIBRARY), &next)?;
            }
            "forget" => {
                ensure!(self.point.is_some(), "Restore point no longer exists.");
                fs::remove_file(dir.join(restore::RECOVERY))?;
            }
            "apply" => {
                let (undo, plan) = self.plan.take().context("Review this desk again.")?;
                let changes = selected(&plan, serde_json::from_value(r["ids"].clone())?)?;
                let live = &self.live.as_ref().context("Scan your desk first.")?.desk;
                let report = restore::execute(&Desktop, &live.displays, &changes, |point| {
                    self.check_disk(&dir)?;
                    if !undo {
                        restore::save(&dir.join(restore::RECOVERY), point)?;
                    }
                    Ok(())
                })?;
                self.messages = report.messages;
                self.update(report.scan);
            }
            _ => bail!("Unknown Dock command."),
        }
        self.plan = None;
        self.version += 1;
        self.load(&dir);
        Ok(self.summary())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use rusty_dock_engine::desk::Endpoint;

    #[test]
    fn inspecting_a_desk_cannot_arm_an_apply_and_stale_reviews_are_rejected() {
        let desk = Desk {
            time: "12:00".into(),
            displays: vec![],
            windows: vec![],
            audio: Some(vec![]),
            devices: None,
        };
        let mut engine = Engine {
            live: Some(Scan {
                desk: desk.clone(),
                warnings: vec![],
            }),
            point: Some(desk),
            version: 42,
            ..Default::default()
        };
        let mut r = json!({"op":"compare","undo":true,"version":42});
        engine.review(&r).unwrap();
        assert!(engine.plan.is_none());
        assert_eq!(engine.version, 42);
        r["op"] = json!("review");
        engine.review(&r).unwrap();
        assert!(engine.plan.is_some());
        assert!(engine.review(&r).is_err());
        r["version"] = json!(engine.version);
        r["op"] = json!("compare");
        engine.review(&r).unwrap();
        assert!(engine.plan.is_none());
    }

    #[test]
    fn review_rejects_unavailable_and_repeated_operations() {
        let before = Endpoint {
            id: "out".into(),
            name: "Speaker".into(),
            output: true,
            roles: vec![],
            level: Some(10),
            muted: Some(false),
        };
        let mut row = Difference {
            label: String::new(),
            detail: String::new(),
            action: Some(Change::Level { before, value: 20 }),
            selected: false,
        };
        let displayed = differences(std::slice::from_ref(&row));
        assert_eq!(displayed[0]["increase"], true);
        assert_eq!(displayed[0]["selected"], false);
        assert!(selected(std::slice::from_ref(&row), vec![0]).is_ok());
        assert!(selected(std::slice::from_ref(&row), vec![0, 0]).is_err());
        row.action = None;
        assert!(selected(&[row], vec![0]).is_err());
        assert!(selected(&[], vec![5]).is_err());
    }

    #[test]
    fn snapshot_names_are_trimmed_and_single_line() {
        assert_eq!(name(&json!({"name":"  Desk  "})).unwrap(), "Desk");
        for n in ["", "A\nB", &"d".repeat(61)] {
            assert!(name(&json!({"name":n})).is_err());
        }
    }
}
