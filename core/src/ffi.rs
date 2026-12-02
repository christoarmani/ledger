//! The only bindings surface (Swift via UniFFI, C# via uniffi-bindgen-cs).

#[derive(uniffi::Record)]
pub struct Money {
    pub cents: i64,
}

#[derive(uniffi::Record)]
pub struct SpikeRow {
    pub id: i64,
    pub payee: String,
    pub memo: Option<String>,
}

#[derive(Debug, thiserror::Error, uniffi::Error)]
pub enum SpikeError {
    #[error("not found: {id}")]
    NotFound { id: i64 },
}

#[uniffi::export]
pub fn core_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

#[derive(uniffi::Object, Default)]
pub struct Spike;

#[uniffi::export]
impl Spike {
    #[uniffi::constructor]
    pub fn new() -> Self {
        Spike
    }
    pub fn balance(&self) -> Money {
        Money { cents: -114_548 }
    }
    pub fn fail(&self, id: i64) -> Result<Money, SpikeError> {
        Err(SpikeError::NotFound { id })
    }
    pub fn row(&self, with_memo: bool) -> SpikeRow {
        SpikeRow { id: 1, payee: "Café Example".into(), memo: with_memo.then(|| "a memo".into()) }
    }
    pub fn rows(&self, n: u32) -> Vec<SpikeRow> {
        (0..n as i64)
            .map(|id| SpikeRow { id, payee: format!("Payee {id}"), memo: (id % 2 == 0).then(|| "m".into()) })
            .collect()
    }
}
