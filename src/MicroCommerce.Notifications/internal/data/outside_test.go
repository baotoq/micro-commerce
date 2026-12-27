package data

import (
	"bufio"
	"fmt"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"github.com/google/uuid"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
)

var account = uuid.MustParse("6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10")

// 019 FR-007
func TestOnlyAVerifiedAddressOfAnEnabledAccountCounts(t *testing.T) {
	user := ""
	mux := http.NewServeMux()
	mux.HandleFunc("POST /realms/micro-commerce/protocol/openid-connect/token", func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		_, _ = fmt.Fprint(w, `{"access_token":"service","token_type":"Bearer","expires_in":60}`)
	})
	mux.HandleFunc("GET /admin/realms/micro-commerce/users/"+account.String(), func(w http.ResponseWriter, r *http.Request) {
		switch {
		case r.Header.Get("Authorization") != "Bearer service":
			w.WriteHeader(http.StatusUnauthorized)
		case user == "":
			w.WriteHeader(http.StatusNotFound)
		default:
			_, _ = fmt.Fprint(w, user)
		}
	})
	server := httptest.NewServer(mux)
	t.Cleanup(server.Close)
	keycloak := NewKeycloak(&conf.Data_Keycloak{Authority: server.URL + "/realms/micro-commerce", ClientId: "id", ClientSecret: "secret"})

	for body, want := range map[string]string{
		`{"enabled":true,"email":"a@b.test","emailVerified":true}`:  "a@b.test",
		`{"enabled":true,"email":"a@b.test","emailVerified":false}`: "",
		`{"enabled":false,"email":"a@b.test","emailVerified":true}`: "",
		`{"enabled":true}`: "",
		"":                 "",
	} {
		user = body
		if got, err := keycloak.VerifiedEmail(t.Context(), account); err != nil || got != want {
			t.Errorf("%s: got %q, %v", body, got, err)
		}
	}
	user = "nonsense"
	if _, err := keycloak.VerifiedEmail(t.Context(), account); err == nil {
		t.Error("an answer that can't be read isn't an Account without an address")
	}
}

// startSMTP answers like an email service, and returns its address and what it was sent.
func startSMTP(t *testing.T, answerToRecipient string) (*SMTP, <-chan string) {
	t.Helper()
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = listener.Close() })
	received := make(chan string, 1)
	go func() {
		conn, err := listener.Accept()
		if err != nil {
			return
		}
		defer conn.Close()
		reply := func(line string) { _, _ = fmt.Fprint(conn, line+"\r\n") }
		reply("220 test")
		var body strings.Builder
		inBody := false
		for lines := bufio.NewScanner(conn); lines.Scan(); {
			line := lines.Text()
			switch {
			case inBody && line == ".":
				inBody = false
				received <- body.String()
				reply("250 ok")
			case inBody:
				body.WriteString(line + "\n")
			case strings.HasPrefix(line, "RCPT"):
				reply(answerToRecipient)
			case line == "QUIT":
				reply("221 bye")
			case line == "DATA":
				inBody = true
				reply("354 go on")
			default:
				reply("250 ok")
			}
		}
	}()
	mailer, err := NewSMTP(&conf.Data_SMTP{Host: "127.0.0.1", Port: int32(listener.Addr().(*net.TCPAddr).Port), From: "no-reply@micro-commerce.test"})
	if err != nil {
		t.Fatal(err)
	}
	return mailer, received
}

func TestAnEmailHasATextAndAnHTMLPartAndEscapesNames(t *testing.T) {
	mailer, received := startSMTP(t, "250 ok")

	err := mailer.Send(t.Context(), "buyer@micro-commerce.test", biz.Message{ID: "n1", Subject: "Removed\r\nBcc: x@y.test", Text: "“<b>Mug</b>” is gone.", Link: "http://localhost:5173/cart"})
	if err != nil {
		t.Fatal(err)
	}

	got := <-received
	for _, want := range []string{"text/plain", "text/html", "<n1@micro-commerce>", "&lt;b&gt;Mug", "http://localhost:5173/cart"} {
		if !strings.Contains(got, want) {
			t.Errorf("the email has no %q:\n%s", want, got)
		}
	}
	if headers, _, _ := strings.Cut(got, "\n\n"); strings.Contains(headers, "\nBcc:") {
		t.Errorf("a name added a header:\n%s", headers)
	}
}

func TestARefusalNeverNamesTheAddress(t *testing.T) {
	mailer, _ := startSMTP(t, "550 no such mailbox buyer@micro-commerce.test")

	err := mailer.Send(t.Context(), "buyer@micro-commerce.test", biz.Message{ID: "n1", Subject: "s", Text: "t", Link: "l"})

	if err == nil || strings.Contains(err.Error(), "buyer@") {
		t.Errorf("got %v", err)
	}
}
