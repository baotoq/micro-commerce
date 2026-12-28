//! Validates the identity provider's access tokens, as every service of the shop does itself.

use std::time::{Duration, Instant};

use anyhow::Context;
use http::HeaderMap;
use http::header::AUTHORIZATION;
use jsonwebtoken::jwk::JwkSet;
use jsonwebtoken::{Algorithm, DecodingKey, Validation, decode, decode_header};
use serde::Deserialize;
use tokio::sync::Mutex;

const ADMIN_ROLE: &str = "admin";

/// How soon the keys may be fetched again. Without a pause, anyone could make this service flood the provider with
/// requests by sending tokens that name made-up keys.
const REFRESH_PAUSE: Duration = Duration::from_secs(10);

/// Why a request is turned away.
#[derive(Debug)]
pub enum Denied {
    /// No token, or not a valid one.
    SignIn,
    /// Signed in, but not as an Admin.
    NotAdmin,
    /// The provider can't be reached, so the token can't be judged.
    Unsure(anyhow::Error),
}

pub struct Auth {
    authority: String,
    audience: String,
    client: reqwest::Client,
    keys: Mutex<Option<Keys>>,
}

#[derive(Clone)]
struct Keys {
    issuer: String,
    set: JwkSet,
    fetched: Instant,
}

#[derive(Deserialize)]
struct Configuration {
    issuer: String,
    jwks_uri: String,
}

#[derive(Deserialize)]
struct Claims {
    #[serde(default)]
    roles: Vec<String>,
}

impl Auth {
    pub fn new(authority: impl Into<String>, audience: impl Into<String>) -> anyhow::Result<Self> {
        let client = reqwest::Client::builder().timeout(Duration::from_secs(10)).build()?;
        Ok(Self { authority: authority.into(), audience: audience.into(), client, keys: Mutex::new(None) })
    }

    /// Lets only an Admin's valid access token through.
    pub async fn admin(&self, headers: &HeaderMap) -> Result<(), Denied> {
        let token = headers
            .get(AUTHORIZATION)
            .and_then(|value| value.to_str().ok())
            .and_then(|value| value.split_once(' '))
            .filter(|(scheme, _)| scheme.eq_ignore_ascii_case("bearer"))
            .map(|(_, token)| token)
            .ok_or(Denied::SignIn)?;
        let key_id = decode_header(token).ok().and_then(|header| header.kid).ok_or(Denied::SignIn)?;

        let keys = self.keys(&key_id).await.map_err(Denied::Unsure)?;
        let key = keys.set.find(&key_id).ok_or(Denied::SignIn)?;
        let key = DecodingKey::try_from(key).map_err(|_| Denied::SignIn)?;

        // The algorithm is fixed here and never taken from the token.
        let mut validation = Validation::new(Algorithm::RS256);
        validation.set_audience(&[&self.audience]);
        validation.set_issuer(&[&keys.issuer]);
        validation.set_required_spec_claims(&["exp", "aud", "iss"]);
        validation.validate_nbf = true;
        let claims = decode::<Claims>(token, &key, &validation).map_err(|_| Denied::SignIn)?.claims;

        if claims.roles.iter().any(|role| role == ADMIN_ROLE) { Ok(()) } else { Err(Denied::NotAdmin) }
    }

    /// The provider's keys, fetched again when the asked one isn't among them: providers change their keys.
    async fn keys(&self, key_id: &str) -> anyhow::Result<Keys> {
        let mut keys = self.keys.lock().await;
        if let Some(known) = keys.as_ref()
            && (known.set.find(key_id).is_some() || known.fetched.elapsed() < REFRESH_PAUSE)
        {
            return Ok(known.clone());
        }

        // The issuer is the address that browsers use, which in a cluster isn't the one that is asked here.
        let configuration: Configuration =
            self.fetch(&format!("{}/.well-known/openid-configuration", self.authority)).await?;
        let set = self.fetch(&configuration.jwks_uri).await?;
        Ok(keys.insert(Keys { issuer: configuration.issuer, set, fetched: Instant::now() }).clone())
    }

    async fn fetch<T: serde::de::DeserializeOwned>(&self, url: &str) -> anyhow::Result<T> {
        let answer = self.client.get(url).send().await.and_then(reqwest::Response::error_for_status);
        answer.context("identity provider")?.json().await.context("identity provider")
    }
}
