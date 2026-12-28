//! The service's HTTP API. The web app's address sends `/api/images` here.

use std::sync::Arc;
use std::time::Duration;

use axum::body::Bytes;
use axum::extract::{DefaultBodyLimit, FromRequest, MatchedPath, Path, Request, State};
use axum::http::{HeaderMap, StatusCode, header};
use axum::response::{IntoResponse, Response};
use axum::routing::{delete, get, post};
use axum::{Json, Router};
use serde::Serialize;
use tokio::sync::Semaphore;
use tower_http::timeout::TimeoutLayer;
use tower_http::trace::TraceLayer;
use tracing::{Span, field};
use uuid::Uuid;

use crate::auth::{Auth, Denied};
use crate::resize::{Refusal, WIDTHS, resize};
use crate::storage::Storage;
use crate::telemetry;

pub const MAX_FILE_BYTES: usize = 10 * 1024 * 1024;

/// Files held in memory at once. The rest wait before their bytes are read.
const UPLOADS: usize = 2;

/// Images unpacked at once. The largest ones take most of the 384 MB that the service may use (039 FR-007).
const RESIZES: usize = 1;

/// Long enough for a large photo on a slow line. It also ends uploads that never finish and would block the others.
const TIMEOUT: Duration = Duration::from_secs(60);

#[derive(Clone)]
struct App {
    auth: Arc<Auth>,
    storage: Storage,
    uploads: Arc<Semaphore>,
    resizes: Arc<Semaphore>,
}

#[derive(Serialize)]
struct Uploaded {
    id: Uuid,
}

pub fn router(auth: Auth, storage: Storage) -> Router {
    let app = App {
        auth: Arc::new(auth),
        storage,
        uploads: Arc::new(Semaphore::new(UPLOADS)),
        resizes: Arc::new(Semaphore::new(RESIZES)),
    };
    Router::new()
        .route("/api/images", post(upload))
        .route("/api/images/{id}", delete(remove))
        .route("/api/images/{id}/{width}", get(read))
        .layer(DefaultBodyLimit::max(MAX_FILE_BYTES))
        .layer(TimeoutLayer::with_status_code(StatusCode::REQUEST_TIMEOUT, TIMEOUT))
        .layer(TraceLayer::new_for_http().make_span_with(start_span).on_request(()).on_response(end_span))
        // Added after the layers, so that the frequent checks leave no traces.
        .route("/health", get(health))
        .with_state(app)
}

/// Takes the file as the request's body and answers with its ID.
async fn upload(State(app): State<App>, request: Request) -> Result<Response, Problem> {
    app.auth.admin(request.headers()).await?;

    let _turn = app.uploads.acquire().await.map_err(Problem::internal)?;
    let file = Bytes::from_request(request, &()).await.map_err(|rejection| match rejection.status() {
        StatusCode::PAYLOAD_TOO_LARGE => Problem::TOO_LARGE,
        _ => Problem::UNREADABLE,
    })?;

    let turn = app.resizes.clone().acquire_owned().await.map_err(Problem::internal)?;
    let span = Span::current();
    let sizes = tokio::task::spawn_blocking(move || {
        // Held by the work and not by the request, which may end sooner.
        let _turn = turn;
        span.in_scope(|| resize(&file))
    })
    .await
    .map_err(Problem::internal)??;

    let id = Uuid::now_v7();
    app.storage.put(id, sizes).await.map_err(Problem::internal)?;
    tracing::info!(%id, "Image uploaded");
    Ok((StatusCode::CREATED, Json(Uploaded { id })).into_response())
}

async fn read(State(app): State<App>, Path((id, width)): Path<(Uuid, u32)>) -> Result<Response, Problem> {
    if !WIDTHS.contains(&width) {
        return Err(Problem::NOT_FOUND);
    }
    let image = app.storage.get(id, width).await.map_err(Problem::internal)?.ok_or(Problem::NOT_FOUND)?;
    let headers = [
        (header::CONTENT_TYPE, "image/webp"),
        // The file behind an ID never changes (039 FR-005).
        (header::CACHE_CONTROL, "public, max-age=31536000, immutable"),
        (header::X_CONTENT_TYPE_OPTIONS, "nosniff"),
    ];
    Ok((headers, image).into_response())
}

async fn remove(State(app): State<App>, Path(id): Path<Uuid>, headers: HeaderMap) -> Result<StatusCode, Problem> {
    app.auth.admin(&headers).await?;
    app.storage.delete(id).await.map_err(Problem::internal)?;
    tracing::info!(%id, "Image deleted");
    Ok(StatusCode::NO_CONTENT)
}

async fn health(State(app): State<App>) -> StatusCode {
    match app.storage.check().await {
        Ok(()) => StatusCode::OK,
        Err(error) => {
            tracing::warn!(%error, "The storage doesn't answer");
            StatusCode::SERVICE_UNAVAILABLE
        }
    }
}

fn start_span(request: &Request) -> Span {
    let method = request.method();
    let route = request.extensions().get::<MatchedPath>().map_or("", MatchedPath::as_str);
    let span = tracing::info_span!(
        "request",
        otel.name = format!("{method} {route}"),
        otel.kind = "server",
        otel.status_code = field::Empty,
        http.request.method = %method,
        http.route = route,
        http.response.status_code = field::Empty,
    );
    telemetry::continue_trace(&span, request.headers());
    span
}

fn end_span(response: &Response, _: Duration, span: &Span) {
    span.record("http.response.status_code", response.status().as_u16());
    if response.status().is_server_error() {
        span.record("otel.status_code", "ERROR");
    }
}

/// A refusal in the form that all services of the shop use (RFC 9457). The web app shows the title.
#[derive(Debug, Serialize)]
struct Problem {
    #[serde(skip_serializing_if = "Option::is_none")]
    r#type: Option<&'static str>,
    title: &'static str,
    #[serde(serialize_with = "as_number")]
    status: StatusCode,
}

impl Problem {
    const SIGN_IN: Self = Self::new(StatusCode::UNAUTHORIZED, None, "Unauthorized");
    const NOT_ADMIN: Self = Self::new(StatusCode::FORBIDDEN, None, "Forbidden");
    const SIGN_IN_UNSURE: Self =
        Self::new(StatusCode::SERVICE_UNAVAILABLE, None, "Sign-in can't be checked right now.");
    const NOT_FOUND: Self = Self::new(StatusCode::NOT_FOUND, None, "Not Found");
    const UNREADABLE: Self = Self::new(StatusCode::BAD_REQUEST, None, "The file couldn't be read.");
    const TOO_LARGE: Self =
        Self::new(StatusCode::PAYLOAD_TOO_LARGE, Some("image-too-large"), "An image must be at most 10 MB.");
    const NOT_AN_IMAGE: Self = Self::new(
        StatusCode::UNSUPPORTED_MEDIA_TYPE,
        Some("image-not-supported"),
        "The file must be a JPEG, PNG or WebP image.",
    );
    const TOO_MANY_PIXELS: Self = Self::new(
        StatusCode::UNPROCESSABLE_ENTITY,
        Some("image-too-many-pixels"),
        "An image must have at most 25 megapixels.",
    );
    const INTERNAL: Self = Self::new(StatusCode::INTERNAL_SERVER_ERROR, None, "Something went wrong.");

    const fn new(status: StatusCode, r#type: Option<&'static str>, title: &'static str) -> Self {
        Self { r#type, title, status }
    }

    fn internal(error: impl std::error::Error + 'static) -> Self {
        tracing::error!(error = &error as &dyn std::error::Error, "The request failed");
        Self::INTERNAL
    }
}

impl IntoResponse for Problem {
    fn into_response(self) -> Response {
        let status = self.status;
        let mut response = (status, [(header::CONTENT_TYPE, "application/problem+json")], Json(self)).into_response();
        if status == StatusCode::UNAUTHORIZED {
            response.headers_mut().insert(header::WWW_AUTHENTICATE, header::HeaderValue::from_static("Bearer"));
        }
        response
    }
}

impl From<Denied> for Problem {
    fn from(denied: Denied) -> Self {
        match denied {
            Denied::SignIn => Self::SIGN_IN,
            Denied::NotAdmin => Self::NOT_ADMIN,
            Denied::Unsure(error) => {
                tracing::warn!("A token can't be checked: {error:#}");
                Self::SIGN_IN_UNSURE
            }
        }
    }
}

impl From<Refusal> for Problem {
    fn from(refusal: Refusal) -> Self {
        match refusal {
            Refusal::NotAnImage => Self::NOT_AN_IMAGE,
            Refusal::TooManyPixels => Self::TOO_MANY_PIXELS,
        }
    }
}

#[allow(clippy::trivially_copy_pass_by_ref)] // Serde passes a reference.
fn as_number<S: serde::Serializer>(status: &StatusCode, serializer: S) -> Result<S::Ok, S::Error> {
    serializer.serialize_u16(status.as_u16())
}
