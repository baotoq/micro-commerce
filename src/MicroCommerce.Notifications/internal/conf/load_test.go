package conf

import (
	"strings"
	"testing"

	"github.com/go-kratos/kratos/v3/config"
	"github.com/go-kratos/kratos/v3/config/env"
	"github.com/go-kratos/kratos/v3/config/file"
)

func TestTheConfigurationComesFromTheEnvironment(t *testing.T) {
	for name, value := range map[string]string{
		"PORT": "5005", "DATABASE_URL": "postgresql://u:p%40@h/db?x=1", "APP_API_TOKEN": "t", "TEMPORAL_ADDRESS": "h:7233", "TEMPORAL_NAMESPACE": "default",
		"OIDC_AUTHORITY": "https://h/realms/r", "OIDC_AUDIENCE": "a", "KEYCLOAK_CLIENT_ID": "id", "KEYCLOAK_CLIENT_SECRET": "s", "SMTP_HOST": "h", "SMTP_PORT": "1025",
		"MAIL_FROM": "a@b.test", "WEB_URL": "http://h",
	} {
		t.Setenv(name, value)
	}
	sources := config.WithSource(env.NewSource(), file.NewSource("../../configs"))

	c, err := Load(sources)
	if err != nil {
		t.Fatal(err)
	}
	if c.Server.Http.Addr != ":5005" || c.Server.Http.Timeout.AsDuration().Seconds() != 10 || c.Data.Smtp.Port != 1025 || c.Data.DatabaseUrl != "postgresql://u:p%40@h/db?x=1" {
		t.Errorf("got %v", c)
	}

	t.Setenv("KEYCLOAK_CLIENT_SECRET", "")
	t.Setenv("WEB_URL", "")
	if _, err := Load(sources); err == nil || !strings.Contains(err.Error(), "data.keycloak.client_secret") || !strings.Contains(err.Error(), "data.web_url") {
		t.Errorf("got %v", err)
	}
}
