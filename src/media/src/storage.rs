//! Keeps the images in Azure Blob Storage, or in its emulator Azurite.

use std::sync::Arc;

use anyhow::{Context, ensure};
use axum::body::Bytes;
use http::{Method, Request, StatusCode};
use object_store::azure::{AzureAccessKey, AzureAuthorizer, AzureCredential, MicrosoftAzure, MicrosoftAzureBuilder};
use object_store::client::HttpRequestBody;
use object_store::path::Path;
use object_store::{Error, ObjectStoreExt, PutPayload};
use uuid::Uuid;

use crate::resize::{Sizes, WIDTHS};

const CONTAINER: &str = "images";

/// One blob for each width of an image, named `{id}/{width}`.
#[derive(Clone)]
pub struct Storage {
    blobs: Arc<MicrosoftAzure>,
}

impl Storage {
    /// Connects with a connection string that names the account, its key and the address of its blobs.
    pub async fn connect(connection_string: &str) -> anyhow::Result<Self> {
        let setting = |name: &str| {
            connection_string
                .split(';')
                .filter_map(|part| part.split_once('='))
                .find(|(key, _)| *key == name)
                .map(|(_, value)| value)
                .with_context(|| format!("the storage connection string has no {name}"))
        };
        let account = setting("AccountName")?;
        let key = setting("AccountKey")?;
        let endpoint = setting("BlobEndpoint")?.trim_end_matches('/');

        create_container(endpoint, account, key).await?;
        let blobs = MicrosoftAzureBuilder::new()
            .with_account(account)
            .with_access_key(key)
            .with_endpoint(endpoint.to_owned())
            .with_allow_http(endpoint.starts_with("http://"))
            .with_container_name(CONTAINER)
            .build()?;
        Ok(Self { blobs: Arc::new(blobs) })
    }

    pub async fn put(&self, id: Uuid, sizes: Sizes) -> Result<(), Error> {
        for (width, size) in WIDTHS.into_iter().zip(sizes) {
            self.blobs.put(&path(id, width), PutPayload::from(size)).await?;
        }
        Ok(())
    }

    /// The image in one of the [`WIDTHS`], or nothing when there is no such image.
    pub async fn get(&self, id: Uuid, width: u32) -> Result<Option<Bytes>, Error> {
        match self.blobs.get(&path(id, width)).await {
            Ok(found) => Ok(Some(found.bytes().await?)),
            Err(Error::NotFound { .. }) => Ok(None),
            Err(error) => Err(error),
        }
    }

    /// Deletes all sizes. An image that is already gone is fine (039 FR-008).
    pub async fn delete(&self, id: Uuid) -> Result<(), Error> {
        for width in WIDTHS {
            match self.blobs.delete(&path(id, width)).await {
                Ok(()) | Err(Error::NotFound { .. }) => {}
                Err(error) => return Err(error),
            }
        }
        Ok(())
    }

    /// Whether the storage answers.
    pub async fn check(&self) -> Result<(), Error> {
        self.get(Uuid::nil(), WIDTHS[0]).await.map(|_| ())
    }
}

fn path(id: Uuid, width: u32) -> Path {
    Path::from(format!("{id}/{width}"))
}

/// `object_store` expects the container to exist, and only signs the request that makes one.
async fn create_container(endpoint: &str, account: &str, key: &str) -> anyhow::Result<()> {
    let credential = AzureCredential::AccessKey(AzureAccessKey::try_new(key)?);
    let mut request = Request::builder()
        .method(Method::PUT)
        .uri(format!("{endpoint}/{CONTAINER}?restype=container"))
        .header(http::header::CONTENT_LENGTH, 0)
        .body(HttpRequestBody::empty())?;
    AzureAuthorizer::new(&credential, account).try_authorize(&mut request)?;

    let request = reqwest::Request::try_from(request.map(|_| ""))?;
    let status = reqwest::Client::new().execute(request).await?.status();
    ensure!(
        status.is_success() || status == StatusCode::CONFLICT,
        "the storage refused to create the container {CONTAINER}: {status}"
    );
    Ok(())
}
