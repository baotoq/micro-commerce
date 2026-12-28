package signin_test

import (
	"errors"
	"net/http"
	"net/http/httptest"
	"testing"
	"time"

	"github.com/go-jose/go-jose/v4/jwt"
	"github.com/google/uuid"

	"github.com/baotoq/micro-commerce/chassis/signin"
	"github.com/baotoq/micro-commerce/chassis/testkit"
)

func newIssuer(t *testing.T) *testkit.Issuer {
	t.Helper()
	issuer, err := testkit.NewIssuer()
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(issuer.Close)
	return issuer
}

func TestTokensAreValidatedAgainstTheIdentityProvider(t *testing.T) {
	issuer, other := newIssuer(t), newIssuer(t)
	auth := signin.NewOIDC(issuer.Authority(), testkit.Audience)
	alice, expires := uuid.New(), time.Now().Add(time.Minute).Truncate(time.Second)
	valid := issuer.Claims(alice, expires)
	sign := func(by *testkit.Issuer, change func(*jwt.Claims), roles ...string) string {
		claims := valid
		change(&claims)
		token, err := by.Sign(claims, roles...)
		if err != nil {
			t.Fatal(err)
		}
		return token
	}
	asIs := func(*jwt.Claims) {}

	if who, err := auth.Authenticate(t.Context(), sign(issuer, asIs)); err != nil || who != (signin.Identity{Account: alice, Expires: who.Expires}) || !who.Expires.Equal(expires) {
		t.Fatalf("got %+v, %v", who, err)
	}
	if who, err := auth.Authenticate(t.Context(), sign(issuer, asIs, "offline_access", "admin")); err != nil || !who.Admin {
		t.Errorf("got %+v, %v for an Admin", who, err)
	}

	for name, token := range map[string]string{
		"nonsense":            "nonsense",
		"another key":         sign(other, asIs),
		"another issuer":      sign(issuer, func(c *jwt.Claims) { c.Issuer = "https://elsewhere.test" }),
		"another audience":    sign(issuer, func(c *jwt.Claims) { c.Audience = jwt.Audience{"micro-commerce-web"} }),
		"expired":             sign(issuer, func(c *jwt.Claims) { c.Expiry = jwt.NewNumericDate(time.Now().Add(-time.Minute)) }),
		"not an Account's ID": sign(issuer, func(c *jwt.Claims) { c.Subject = "service" }),
	} {
		if _, err := auth.Authenticate(t.Context(), token); !errors.Is(err, signin.ErrUnauthenticated) {
			t.Errorf("%s: got %v", name, err)
		}
	}
}

func TestAnUnreachableIdentityProviderIsNotTheTokensFault(t *testing.T) {
	provider := httptest.NewServer(http.NotFoundHandler())
	t.Cleanup(provider.Close)
	if _, err := signin.NewOIDC(provider.URL, "x").Authenticate(t.Context(), "token"); err == nil || errors.Is(err, signin.ErrUnauthenticated) {
		t.Errorf("got %v", err)
	}
}
