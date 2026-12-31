package conf

import (
	"strings"
	"testing"

	"github.com/baotoq/micro-commerce/chassis/config"
)

func TestTheConfigurationComesFromTheEnvironment(t *testing.T) {
	for name, value := range map[string]string{
		"PORT": "5005", "DATABASE_URL": "postgresql://u:p%40@h/db?x=1", "APP_API_TOKEN": "t", "TEMPORAL_ADDRESS": "h:7233", "TEMPORAL_NAMESPACE": "default",
		"OIDC_AUTHORITY": "https://h/realms/r", "OIDC_AUDIENCE": "a", "KEYCLOAK_CLIENT_ID": "id", "KEYCLOAK_CLIENT_SECRET": "s", "SMTP_HOST": "h", "SMTP_PORT": "1025",
		"MAIL_FROM": "a@b.test", "WEB_URL": "http://h",
	} {
		t.Setenv(name, value)
	}
	const path = "../../configs"

	c := &Bootstrap{}
	if err := config.Load(path, c); err != nil {
		t.Fatal(err)
	}
	if c.Server.Http.Addr != "127.0.0.1:5005" || c.Server.Http.Timeout.AsDuration().Seconds() != 10 || c.Data.Smtp.Port != 1025 || c.Data.DatabaseUrl != "postgresql://u:p%40@h/db?x=1" {
		t.Errorf("got %v", c)
	}

	// As in a container.
	t.Setenv("HOST", "0.0.0.0")
	if err := config.Load(path, c); err != nil || c.Server.Http.Addr != "0.0.0.0:5005" {
		t.Errorf("got %v and %v", c, err)
	}

	t.Setenv("KEYCLOAK_CLIENT_SECRET", "")
	t.Setenv("WEB_URL", "")
	if err := config.Load(path, &Bootstrap{}); err == nil || !strings.Contains(err.Error(), "data.keycloak.client_secret") || !strings.Contains(err.Error(), "data.web_url") {
		t.Errorf("got %v", err)
	}
}
