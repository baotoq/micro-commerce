package server

import (
	"crypto/rand"
	"crypto/rsa"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"testing"
	"time"

	"github.com/go-jose/go-jose/v4"
	"github.com/go-jose/go-jose/v4/jwt"

	"github.com/baotoq/micro-commerce/notifications/internal/conf"
)

// In the cluster the service asks another address than the one that tokens carry.
const publicIssuer = "http://localhost:8080/realms/micro-commerce"

func TestTokensAreValidatedAgainstTheIdentityProvider(t *testing.T) {
	key, other := newKey(t), newKey(t)
	mux := http.NewServeMux()
	provider := httptest.NewServer(mux)
	t.Cleanup(provider.Close)
	mux.HandleFunc("/realms/micro-commerce/.well-known/openid-configuration", func(w http.ResponseWriter, _ *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]string{"issuer": publicIssuer, "jwks_uri": provider.URL + "/keys"})
	})
	mux.HandleFunc("/keys", func(w http.ResponseWriter, _ *http.Request) {
		_ = json.NewEncoder(w).Encode(jose.JSONWebKeySet{Keys: []jose.JSONWebKey{{Key: key.Public(), KeyID: "1", Algorithm: "RS256", Use: "sig"}}})
	})
	auth := NewOIDC(&conf.Server_Auth{Authority: provider.URL + "/realms/micro-commerce", Audience: "micro-commerce-api"})
	expires := time.Now().Add(time.Minute).Truncate(time.Second)
	valid := jwt.Claims{Issuer: publicIssuer, Subject: alice.String(), Audience: jwt.Audience{"micro-commerce-api", "account"}, Expiry: jwt.NewNumericDate(expires)}

	who, err := auth.Authenticate(t.Context(), sign(t, key, valid))
	if err != nil || who.Account != alice || !who.Expires.Equal(expires) {
		t.Fatalf("got %+v, %v", who, err)
	}

	for name, token := range map[string]string{
		"nonsense":            "nonsense",
		"another key":         sign(t, other, valid),
		"another issuer":      sign(t, key, change(valid, func(c *jwt.Claims) { c.Issuer = "https://elsewhere.test" })),
		"another audience":    sign(t, key, change(valid, func(c *jwt.Claims) { c.Audience = jwt.Audience{"micro-commerce-web"} })),
		"expired":             sign(t, key, change(valid, func(c *jwt.Claims) { c.Expiry = jwt.NewNumericDate(time.Now().Add(-time.Minute)) })),
		"not an Account's ID": sign(t, key, change(valid, func(c *jwt.Claims) { c.Subject = "service" })),
	} {
		if _, err := auth.Authenticate(t.Context(), token); !errors.Is(err, ErrUnauthenticated) {
			t.Errorf("%s: got %v", name, err)
		}
	}
}

func TestAnUnreachableIdentityProviderIsNotTheTokensFault(t *testing.T) {
	provider := httptest.NewServer(http.NotFoundHandler())
	t.Cleanup(provider.Close)
	if _, err := NewOIDC(&conf.Server_Auth{Authority: provider.URL, Audience: "x"}).Authenticate(t.Context(), "token"); err == nil || errors.Is(err, ErrUnauthenticated) {
		t.Errorf("got %v", err)
	}
}

func newKey(t *testing.T) *rsa.PrivateKey {
	t.Helper()
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		t.Fatal(err)
	}
	return key
}

func sign(t *testing.T, key *rsa.PrivateKey, claims jwt.Claims) string {
	t.Helper()
	signer, err := jose.NewSigner(jose.SigningKey{Algorithm: jose.RS256, Key: jose.JSONWebKey{Key: key, KeyID: "1"}}, nil)
	if err != nil {
		t.Fatal(err)
	}
	token, err := jwt.Signed(signer).Claims(claims).Serialize()
	if err != nil {
		t.Fatal(err)
	}
	return token
}

func change(c jwt.Claims, by func(*jwt.Claims)) jwt.Claims {
	by(&c)
	return c
}
