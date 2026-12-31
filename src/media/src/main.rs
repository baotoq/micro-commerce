use std::net::{IpAddr, Ipv4Addr};

use anyhow::Context;
use media::auth::Auth;
use media::storage::Storage;
use media::{http, telemetry};
use tokio::net::TcpListener;
use tokio::signal::unix::{SignalKind, signal};

fn main() -> anyhow::Result<()> {
    let telemetry = telemetry::start()?;
    let result = serve();
    if let Err(error) = &result {
        tracing::error!("Media stopped: {error:#}");
    }
    telemetry.stop();
    result
}

#[tokio::main]
async fn serve() -> anyhow::Result<()> {
    let auth = Auth::new(setting("OIDC_AUTHORITY")?, setting("OIDC_AUDIENCE")?)?;
    let storage = Storage::connect(&setting("STORAGE_CONNECTION_STRING")?).await?;
    let port = setting("PORT")?.parse().context("PORT")?;

    // Only this machine, unless a container says that others may reach it.
    let host =
        std::env::var("HOST").map_or(Ok(IpAddr::V4(Ipv4Addr::LOCALHOST)), |host| host.parse()).context("HOST")?;

    let listener = TcpListener::bind((host, port)).await?;
    tracing::info!(port, "Media is ready");
    axum::serve(listener, http::router(auth, storage)).with_graceful_shutdown(stopped()?).await?;
    Ok(())
}

fn setting(name: &str) -> anyhow::Result<String> {
    std::env::var(name).with_context(|| format!("{name} isn't set"))
}

/// Ends when the program is asked to stop. Requests that are being answered are finished first.
fn stopped() -> anyhow::Result<impl Future<Output = ()>> {
    let mut terminate = signal(SignalKind::terminate())?;
    let mut interrupt = signal(SignalKind::interrupt())?;
    Ok(async move {
        tokio::select! {
            _ = terminate.recv() => {}
            _ = interrupt.recv() => {}
        }
    })
}
