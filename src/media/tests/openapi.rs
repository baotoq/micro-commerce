//! `openapi.yaml` describes the service to whoever calls it over HTTP. Run this with `UPDATE_OPENAPI=1` after a change, and
//! commit the file.

use std::{env, fs};

#[test]
fn the_file_describes_the_service() {
    let path = concat!(env!("CARGO_MANIFEST_DIR"), "/openapi.yaml");
    let described = media::http::openapi().to_yaml().unwrap();
    if env::var("UPDATE_OPENAPI").is_ok_and(|v| v == "1") {
        fs::write(path, &described).unwrap();
    }
    let committed = fs::read_to_string(path).unwrap_or_default();
    assert!(
        committed == described,
        "openapi.yaml no longer describes the service. Run this test with UPDATE_OPENAPI=1."
    );
}
