package data

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"strings"
	"time"

	"github.com/google/uuid"
	"go.opentelemetry.io/contrib/instrumentation/net/http/otelhttp"
	"golang.org/x/oauth2"
	"golang.org/x/oauth2/clientcredentials"

	"github.com/baotoq/micro-commerce/notifications/internal/conf"
)

// Keycloak looks up Accounts in the identity provider. The service keeps no email addresses of its own, so a changed
// or unverified address counts at once.
type Keycloak struct {
	client *http.Client
	users  string
}

// NewKeycloak signs in as the service itself.
func NewKeycloak(c *conf.Data_Keycloak) *Keycloak {
	plain := &http.Client{Timeout: 10 * time.Second, Transport: otelhttp.NewTransport(http.DefaultTransport)}
	credentials := clientcredentials.Config{ClientID: c.ClientId, ClientSecret: c.ClientSecret, TokenURL: c.Authority + "/protocol/openid-connect/token"}
	client := credentials.Client(context.WithValue(context.Background(), oauth2.HTTPClient, plain))
	client.Timeout = plain.Timeout
	return &Keycloak{client: client, users: strings.Replace(c.Authority, "/realms/", "/admin/realms/", 1) + "/users/"}
}

func (k *Keycloak) VerifiedEmail(ctx context.Context, account uuid.UUID) (string, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, k.users+account.String(), nil)
	if err != nil {
		return "", err
	}
	resp, err := k.client.Do(req)
	if err != nil {
		return "", fmt.Errorf("look up Account: %w", err)
	}
	defer resp.Body.Close()
	if resp.StatusCode == http.StatusNotFound {
		return "", nil
	}
	if resp.StatusCode != http.StatusOK {
		return "", fmt.Errorf("look up Account: the identity provider answered %d", resp.StatusCode)
	}

	var user struct {
		Email         string `json:"email"`
		EmailVerified bool   `json:"emailVerified"`
		Enabled       bool   `json:"enabled"`
	}
	if err := json.NewDecoder(resp.Body).Decode(&user); err != nil {
		return "", fmt.Errorf("look up Account: %w", err)
	}
	if !user.Enabled || !user.EmailVerified {
		return "", nil
	}
	return user.Email, nil
}
