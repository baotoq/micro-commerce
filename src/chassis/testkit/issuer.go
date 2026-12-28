// Package testkit is what the tests of the shop's Go services share.
package testkit

import (
	"crypto/rand"
	"crypto/rsa"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"time"

	"github.com/go-jose/go-jose/v4"
	"github.com/go-jose/go-jose/v4/jwt"
	"github.com/google/uuid"
)

const (
	// Audience is what the shop's access tokens are for.
	Audience = "micro-commerce-api"
	keyID    = "1"
)

// Issuer is a small identity provider that signs whatever tokens a test asks for.
type Issuer struct {
	// Name is what the tokens say. In the cluster that isn't the address that the services ask.
	Name   string
	server *httptest.Server
	key    *rsa.PrivateKey
}

// NewIssuer starts one. Close it.
func NewIssuer() (*Issuer, error) {
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		return nil, err
	}
	mux := http.NewServeMux()
	i := &Issuer{Name: "http://localhost:8080/realms/micro-commerce", server: httptest.NewServer(mux), key: key}
	mux.HandleFunc("/.well-known/openid-configuration", func(w http.ResponseWriter, _ *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]string{"issuer": i.Name, "jwks_uri": i.server.URL + "/keys"})
	})
	mux.HandleFunc("/keys", func(w http.ResponseWriter, _ *http.Request) {
		_ = json.NewEncoder(w).Encode(jose.JSONWebKeySet{Keys: []jose.JSONWebKey{{Key: key.Public(), KeyID: keyID, Algorithm: "RS256", Use: "sig"}}})
	})
	return i, nil
}

// Close stops it.
func (i *Issuer) Close() { i.server.Close() }

// Authority is the address that a service asks.
func (i *Issuer) Authority() string { return i.server.URL }

// Claims are those of a valid access token.
func (i *Issuer) Claims(account uuid.UUID, expires time.Time) jwt.Claims {
	return jwt.Claims{Issuer: i.Name, Subject: account.String(), Audience: jwt.Audience{Audience, "account"}, Expiry: jwt.NewNumericDate(expires)}
}

// Sign makes a token of the claims, with the Account's roles.
func (i *Issuer) Sign(claims jwt.Claims, roles ...string) (string, error) {
	signer, err := jose.NewSigner(jose.SigningKey{Algorithm: jose.RS256, Key: jose.JSONWebKey{Key: i.key, KeyID: keyID}}, nil)
	if err != nil {
		return "", err
	}
	return jwt.Signed(signer).Claims(claims).Claims(map[string]any{"roles": roles}).Serialize()
}
