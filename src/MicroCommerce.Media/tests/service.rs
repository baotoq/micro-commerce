//! Runs the whole service against the real Azurite and Keycloak. The images are the `AppHost`'s.

use std::io::Cursor;
use std::net::Ipv4Addr;
use std::sync::{Arc, Weak};
use std::time::Duration;

use image::{ImageFormat, RgbImage};
use media::auth::Auth;
use media::http::{MAX_FILE_BYTES, router};
use media::storage::Storage;
use reqwest::{Client, Response, StatusCode};
use serde_json::Value;
use testcontainers::core::wait::HttpWaitStrategy;
use testcontainers::core::{IntoContainerPort, WaitFor};
use testcontainers::runners::AsyncRunner;
use testcontainers::{ContainerAsync, GenericImage, ImageExt};
use tokio::sync::Mutex;
use uuid::Uuid;

/// The realm that the shop runs with.
const REALM: &str = include_str!("../../../deploy/k8s/infra/keycloak/realms/micro-commerce-realm.json");
const AUDIENCE: &str = "micro-commerce-api";

/// What all tests share. The last one to end takes it down.
struct Stack {
    _azurite: ContainerAsync<GenericImage>,
    _keycloak: ContainerAsync<GenericImage>,
    storage: String,
    authority: String,
    password: String,
}

static STACK: Mutex<Weak<Stack>> = Mutex::const_new(Weak::new());

impl Stack {
    async fn shared() -> Arc<Self> {
        let mut shared = STACK.lock().await;
        if let Some(running) = shared.upgrade() {
            return running;
        }
        let started = Arc::new(Self::start().await);
        *shared = Arc::downgrade(&started);
        started
    }

    async fn start() -> Self {
        // Every run has its own password and key. Two IDs without dashes are 64 digits, a valid key in base64.
        let password = Uuid::new_v4().to_string();
        let key = format!("{}{}", Uuid::new_v4().simple(), Uuid::new_v4().simple());

        let azurite = GenericImage::new("mcr.microsoft.com/azure-storage/azurite", "3.38.0")
            .with_exposed_port(10_000.tcp())
            .with_wait_for(WaitFor::message_on_stdout("Azurite Blob service successfully listens"))
            .with_cmd(["azurite-blob", "--blobHost", "0.0.0.0", "--disableProductStyleUrl"])
            .with_env_var("AZURITE_ACCOUNTS", format!("shop:{key}"));
        let ready = HttpWaitStrategy::new("/realms/micro-commerce")
            .with_port(8080.tcp())
            .with_expected_status_code(StatusCode::OK)
            .with_poll_interval(Duration::from_millis(500));
        let keycloak = GenericImage::new("quay.io/keycloak/keycloak", "26.8")
            .with_exposed_port(8080.tcp())
            .with_wait_for(WaitFor::http(ready))
            .with_cmd(["start-dev", "--import-realm"])
            .with_copy_to("/opt/keycloak/data/import/micro-commerce-realm.json", REALM.as_bytes().to_vec())
            .with_env_var("MC_BUYER_PASSWORD", &password)
            .with_env_var("MC_ADMIN_PASSWORD", &password)
            .with_env_var("MC_NOTIFICATIONS_CLIENT_SECRET", &password)
            .with_startup_timeout(Duration::from_mins(3));
        let (azurite, keycloak) = tokio::join!(azurite.start(), keycloak.start());
        let (azurite, keycloak) = (azurite.unwrap(), keycloak.unwrap());

        let blobs = azurite.get_host_port_ipv4(10_000).await.unwrap();
        let realms = keycloak.get_host_port_ipv4(8080).await.unwrap();
        Self {
            storage: format!(
                "DefaultEndpointsProtocol=http;AccountName=shop;AccountKey={key};BlobEndpoint=http://127.0.0.1:{blobs}/shop;"
            ),
            authority: format!("http://127.0.0.1:{realms}/realms/micro-commerce"),
            _azurite: azurite,
            _keycloak: keycloak,
            password,
        }
    }

    /// Signs in as one of the realm's Accounts.
    async fn token(&self, account: &str) -> String {
        let form = format!(
            "grant_type=password&client_id=micro-commerce-tests&scope=openid&username={account}&password={}",
            self.password
        );
        let answer = Client::new()
            .post(format!("{}/protocol/openid-connect/token", self.authority))
            .header("Content-Type", "application/x-www-form-urlencoded")
            .body(form)
            .send()
            .await
            .unwrap();
        let answer: Value = answer.json().await.unwrap();
        answer["access_token"].as_str().unwrap_or_else(|| panic!("no token: {answer}")).to_owned()
    }
}

/// One copy of the service. It ends with the test.
struct Service {
    stack: Arc<Stack>,
    url: String,
    client: Client,
}

impl Service {
    async fn start() -> Self {
        let stack = Stack::shared().await;
        let auth = Auth::new(&stack.authority, AUDIENCE).unwrap();
        Self::start_with(stack, auth).await
    }

    async fn start_with(stack: Arc<Stack>, auth: Auth) -> Self {
        let storage = Storage::connect(&stack.storage).await.unwrap();
        let listener = tokio::net::TcpListener::bind((Ipv4Addr::LOCALHOST, 0)).await.unwrap();
        let url = format!("http://{}", listener.local_addr().unwrap());
        tokio::spawn(async move { axum::serve(listener, router(auth, storage)).await });
        Self { stack, url, client: Client::new() }
    }

    async fn upload(&self, token: Option<&str>, file: Vec<u8>) -> Response {
        let request = self.client.post(format!("{}/api/images", self.url)).body(file);
        let request = if let Some(token) = token { request.bearer_auth(token) } else { request };
        request.send().await.unwrap()
    }

    async fn uploaded(&self, token: &str, file: Vec<u8>) -> String {
        let answer = self.upload(Some(token), file).await;
        assert_eq!(answer.status(), StatusCode::CREATED);
        answer.json::<Value>().await.unwrap()["id"].as_str().unwrap().to_owned()
    }

    async fn get(&self, path: &str) -> Response {
        self.client.get(format!("{}{path}", self.url)).send().await.unwrap()
    }

    async fn delete(&self, token: Option<&str>, id: &str) -> StatusCode {
        let request = self.client.delete(format!("{}/api/images/{id}", self.url));
        let request = if let Some(token) = token { request.bearer_auth(token) } else { request };
        request.send().await.unwrap().status()
    }
}

fn photo(width: u32, height: u32) -> Vec<u8> {
    let mut file = Cursor::new(Vec::new());
    RgbImage::from_pixel(width, height, image::Rgb([200, 60, 60])).write_to(&mut file, ImageFormat::Jpeg).unwrap();
    file.into_inner()
}

#[tokio::test]
async fn an_admin_uploads_an_image_and_anyone_sees_it_in_every_size() {
    let service = Service::start().await;
    let admin = service.stack.token("admin").await;

    let id = service.uploaded(&admin, photo(2000, 1000)).await;

    for width in [320, 800, 1600] {
        let answer = service.get(&format!("/api/images/{id}/{width}")).await;
        assert_eq!(answer.status(), StatusCode::OK);
        assert_eq!(answer.headers()["content-type"], "image/webp");
        assert_eq!(answer.headers()["cache-control"], "public, max-age=31536000, immutable");
        assert_eq!(answer.headers()["x-content-type-options"], "nosniff");
        assert_eq!(image::load_from_memory(&answer.bytes().await.unwrap()).unwrap().width(), width);
    }
}

#[tokio::test]
async fn an_image_can_be_deleted_more_than_once() {
    let service = Service::start().await;
    let admin = service.stack.token("admin").await;
    let id = service.uploaded(&admin, photo(400, 400)).await;

    assert_eq!(service.delete(Some(&admin), &id).await, StatusCode::NO_CONTENT);
    assert_eq!(service.get(&format!("/api/images/{id}/320")).await.status(), StatusCode::NOT_FOUND);
    assert_eq!(service.delete(Some(&admin), &id).await, StatusCode::NO_CONTENT);
}

#[tokio::test]
async fn only_an_admin_uploads_and_deletes() {
    let service = Service::start().await;
    let admin = service.stack.token("admin").await;
    let buyer = service.stack.token("buyer").await;
    let id = service.uploaded(&admin, photo(400, 400)).await;
    let (rest, signature) = admin.rsplit_once('.').unwrap();
    let forged = format!("{rest}.{}", signature.chars().rev().collect::<String>());

    let turned_away = [
        (None, StatusCode::UNAUTHORIZED),
        (Some("nonsense"), StatusCode::UNAUTHORIZED),
        (Some(forged.as_str()), StatusCode::UNAUTHORIZED),
        (Some(buyer.as_str()), StatusCode::FORBIDDEN),
    ];
    for (token, status) in turned_away {
        assert_eq!(service.upload(token, photo(10, 10)).await.status(), status, "{token:?}");
        assert_eq!(service.delete(token, &id).await, status, "{token:?}");
    }
    assert_eq!(service.get(&format!("/api/images/{id}/320")).await.status(), StatusCode::OK);
}

#[tokio::test]
async fn a_token_for_another_service_is_refused() {
    let stack = Stack::shared().await;
    let auth = Auth::new(&stack.authority, "another-service").unwrap();
    let service = Service::start_with(stack, auth).await;
    let admin = service.stack.token("admin").await;

    assert_eq!(service.upload(Some(&admin), photo(10, 10)).await.status(), StatusCode::UNAUTHORIZED);
}

#[tokio::test]
async fn without_the_identity_provider_reading_still_works() {
    let service = Service::start().await;
    let admin = service.stack.token("admin").await;
    let id = service.uploaded(&admin, photo(10, 10)).await;
    let auth = Auth::new("http://127.0.0.1:1", AUDIENCE).unwrap();
    let service = Service::start_with(service.stack, auth).await;

    assert_eq!(service.upload(Some(&admin), photo(10, 10)).await.status(), StatusCode::SERVICE_UNAVAILABLE);
    assert_eq!(service.get(&format!("/api/images/{id}/320")).await.status(), StatusCode::OK);
}

#[tokio::test]
async fn a_file_that_is_no_use_is_refused_with_the_reason() {
    let service = Service::start().await;
    let admin = service.stack.token("admin").await;

    let refused = [
        (b"Just some text.".to_vec(), StatusCode::UNSUPPORTED_MEDIA_TYPE, "image-not-supported"),
        (vec![0; MAX_FILE_BYTES + 1], StatusCode::PAYLOAD_TOO_LARGE, "image-too-large"),
        (photo(6000, 5000), StatusCode::UNPROCESSABLE_ENTITY, "image-too-many-pixels"),
    ];
    for (file, status, reason) in refused {
        let answer = service.upload(Some(&admin), file).await;
        assert_eq!(answer.status(), status);
        assert_eq!(answer.headers()["content-type"], "application/problem+json");
        assert_eq!(answer.json::<Value>().await.unwrap()["type"], reason);
    }
}

#[tokio::test]
async fn uploads_at_the_same_time_all_succeed() {
    let service = Arc::new(Service::start().await);
    let admin = service.stack.token("admin").await;

    let uploads: Vec<_> = (0..9)
        .map(|_| {
            let (service, admin) = (service.clone(), admin.clone());
            tokio::spawn(async move { service.uploaded(&admin, photo(3000, 2000)).await })
        })
        .collect();

    for upload in uploads {
        let id = upload.await.unwrap();
        assert_eq!(service.get(&format!("/api/images/{id}/1600")).await.status(), StatusCode::OK);
    }
}

#[tokio::test]
async fn unknown_images_and_widths_are_not_found() {
    let service = Service::start().await;
    let admin = service.stack.token("admin").await;
    let id = service.uploaded(&admin, photo(10, 10)).await;

    assert_eq!(service.get(&format!("/api/images/{id}/500")).await.status(), StatusCode::NOT_FOUND);
    assert_eq!(service.get(&format!("/api/images/{}/320", Uuid::new_v4())).await.status(), StatusCode::NOT_FOUND);
}

#[tokio::test]
async fn it_reports_that_it_is_healthy() {
    let service = Service::start().await;

    assert_eq!(service.get("/health").await.status(), StatusCode::OK);
}
