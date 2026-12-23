//! Categories: nested parent:child up to 3 levels.

use crate::ledger::{ids, invalid, name_taken, other_capitals, Error, Ledger, Result};
use rusqlite::{params, Connection, OptionalExtension};
use std::collections::HashMap;

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum CategoryFilter {
    All,
    Income,
    Expense,
    Transfer,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct CategoryRow {
    /// Category id, or the account id for a transfer row.
    pub id: i64,
    pub parent_id: Option<i64>,
    pub name: String,
    /// "Auto:Fuel", or "[Savings]" for a transfer.
    pub full_name: String,
    /// income | expense | transfer
    pub kind: String,
    pub description: String,
    pub hidden: bool,
    pub depth: u8,
}

/// id -> (parent id, own name), for every category.
pub(crate) fn parents(c: &Connection) -> Result<HashMap<i64, (Option<i64>, String)>> {
    let mut st = c.prepare("SELECT id, parent_id, name FROM categories")?;
    let rows = st.query_map([], |r| Ok((r.get(0)?, (r.get(1)?, r.get(2)?))))?;
    Ok(rows.collect::<rusqlite::Result<_>>()?)
}

/// id -> full "A:B:C" name, for every category.
pub(crate) fn full_names(c: &Connection) -> Result<HashMap<i64, String>> {
    let by_id = parents(c)?;
    Ok(by_id
        .keys()
        .map(|id| {
            let mut parts = vec![];
            let mut cur = Some(*id);
            while let Some(c) = cur {
                let Some((p, n)) = by_id.get(&c) else { break };
                parts.push(n.as_str());
                cur = *p;
                if parts.len() > 3 {
                    break;
                }
            }
            parts.reverse();
            (*id, parts.join(":"))
        })
        .collect())
}

fn depth(c: &Connection, id: i64) -> Result<u8> {
    let mut d = 0;
    let mut cur = Some(id);
    while let Some(x) = cur {
        d += 1;
        cur = c.query_row("SELECT parent_id FROM categories WHERE id = ?1", [x], |r| r.get(0)).optional()?.ok_or(Error::NotFound)?;
        if d > 3 {
            break;
        }
    }
    Ok(d)
}

impl Ledger {
    pub fn create_category(&mut self, parent_id: Option<i64>, name: &str, income: bool, description: &str) -> Result<i64> {
        let name = name.trim().to_string();
        if name.is_empty() || name.contains(':') {
            return invalid("Enter a category name without a colon (:).");
        }
        if let Some(p) = parent_id {
            if depth(&self.conn, p)? >= 3 {
                return invalid("Categories can be at most 3 levels deep.");
            }
        }
        other_capitals(&self.conn, "SELECT name FROM categories WHERE ifnull(parent_id, 0) = ifnull(?1, 0)", [parent_id], "a category", &name)?;
        let r = self.mutate("New Category", |t| {
            t.insert(
                "categories",
                "INSERT INTO categories (parent_id, name, kind, description) VALUES (?1, ?2, ?3, ?4)",
                params![parent_id, name, if income { "income" } else { "expense" }, description],
            )
        });
        name_taken(r, "a category", &name)
    }

    pub fn edit_category(&mut self, id: i64, name: &str, income: bool, description: &str, hidden: bool) -> Result<()> {
        let name = name.trim().to_string();
        if name.is_empty() || name.contains(':') {
            return invalid("Enter a category name without a colon (:).");
        }
        other_capitals(
            &self.conn,
            "SELECT name FROM categories WHERE id <> ?1 AND ifnull(parent_id, 0) = (SELECT ifnull(parent_id, 0) FROM categories WHERE id = ?1)
             AND (SELECT name FROM categories WHERE id = ?1) <> ?2",
            params![id, name],
            "a category",
            &name,
        )?;
        let r = self.mutate("Edit Category", |t| {
            t.change(
                "categories",
                id,
                "UPDATE categories SET name = ?2, kind = ?3, description = ?4, hidden = ?5 WHERE id = ?1",
                params![id, name, if income { "income" } else { "expense" }, description, hidden],
            )
        });
        name_taken(r, "a category", &name)
    }

    /// Deletes a category. If it's in use, `replacement` is required and every use is re-pointed to it.
    /// A category with subcategories can't be deleted (delete or move those first).
    /// True when entries, schedules or payees use the category, so deleting it needs a replacement.
    pub fn category_in_use(&self, id: i64) -> Result<bool> {
        Ok(self.conn.query_row(
            "SELECT EXISTS(SELECT 1 FROM splits WHERE category_id = ?1) OR EXISTS(SELECT 1 FROM schedule_line_splits WHERE category_id = ?1)
             OR EXISTS(SELECT 1 FROM payees WHERE memo_category_id = ?1)",
            [id],
            |r| r.get(0),
        )?)
    }

    pub fn delete_category(&mut self, id: i64, replacement: Option<i64>) -> Result<()> {
        if replacement == Some(id) {
            return invalid("replacement is the same category");
        }
        self.mutate("Delete Category", |t| {
            let kids: i64 = t.conn().query_row("SELECT count(*) FROM categories WHERE parent_id = ?1", [id], |r| r.get(0))?;
            if kids > 0 {
                return invalid("This category has subcategories");
            }
            let uses = [
                ("splits", "SELECT id FROM splits WHERE category_id = ?1", "UPDATE splits SET category_id = ?2 WHERE id = ?1"),
                ("schedule_line_splits", "SELECT id FROM schedule_line_splits WHERE category_id = ?1", "UPDATE schedule_line_splits SET category_id = ?2 WHERE id = ?1"),
                ("payees", "SELECT id FROM payees WHERE memo_category_id = ?1", "UPDATE payees SET memo_category_id = ?2 WHERE id = ?1"),
            ];
            for (tbl, find, upd) in uses {
                let ids = ids(t.conn(), find, [id])?;
                if !ids.is_empty() && replacement.is_none() {
                    return invalid("This category is in use. Choose a replacement.");
                }
                for rid in ids {
                    t.change(tbl, rid, upd, params![rid, replacement])?;
                }
            }
            t.change("categories", id, "DELETE FROM categories WHERE id = ?1", [id])
        })
    }

    /// All categories (and transfers as "[Account]"), sorted by full name, filtered by search text and type.
    pub fn categories(&self, search: &str, filter: CategoryFilter) -> Result<Vec<CategoryRow>> {
        let names = full_names(&self.conn)?;
        let q = search.trim().to_lowercase();
        let mut out = Vec::new();
        if filter != CategoryFilter::Transfer {
            let mut st = self.conn.prepare("SELECT id, parent_id, name, kind, description, hidden FROM categories")?;
            let rows = st.query_map([], |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get::<_, String>(3)?, r.get(4)?, r.get(5)?)))?;
            for r in rows {
                let (id, parent_id, name, kind, description, hidden): (i64, Option<i64>, String, String, String, bool) = r?;
                let keep = match filter {
                    CategoryFilter::Income => kind == "income",
                    CategoryFilter::Expense => kind == "expense",
                    _ => true,
                };
                let full = names.get(&id).cloned().unwrap_or_else(|| name.clone());
                if keep && full.to_lowercase().contains(&q) {
                    out.push(CategoryRow { id, parent_id, depth: full.matches(':').count() as u8 + 1, name, full_name: full, kind, description, hidden });
                }
            }
        }
        if matches!(filter, CategoryFilter::All | CategoryFilter::Transfer) {
            for a in self.accounts()? {
                let full = format!("[{}]", a.name);
                if full.to_lowercase().contains(&q) {
                    out.push(CategoryRow { id: a.id, parent_id: None, name: a.name, full_name: full, kind: "transfer".into(), description: String::new(), hidden: a.closed, depth: 1 });
                }
            }
        }
        out.sort_by_key(|a| a.full_name.to_lowercase());
        Ok(out)
    }
}
