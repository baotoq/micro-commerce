package main

import (
	"bytes"
	"context"
	"crypto/rand"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/url"
	"os"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"github.com/go-kratos/kratos/v3/config"
	"github.com/go-kratos/kratos/v3/config/env"
	"github.com/go-kratos/kratos/v3/config/file"
	"github.com/google/uuid"
	"github.com/jackc/pgx/v5/pgxpool"
	"github.com/testcontainers/testcontainers-go"
	"github.com/testcontainers/testcontainers-go/modules/postgres"
	"github.com/testcontainers/testcontainers-go/wait"
	"go.temporal.io/sdk/client"

	"github.com/baotoq/micro-commerce/notifications/internal/conf"
)

// The tests of this package run the whole service, put together as in production, against the real PostgreSQL, Temporal,
// Keycloak and Mailpit. They share those, so each test makes Accounts of its own. The images are the AppHost's.
const (
	postgresImage = "postgres:18-alpine"
	temporalImage = "temporalio/temporal:1.11.0"
	keycloakImage = "quay.io/keycloak/keycloak:26.8"
	mailpitImage  = "axllent/mailpit:v1.35.1"

	// The realm that the Marketplace runs with, so a client that lacks a permission there fails here.
	realmFile = "../../../../deploy/k8s/infra/keycloak/realms/micro-commerce-realm.json"

	sidecarToken = "sidecar"
	patience     = 30 * time.Second
)

// Every run has its own passwords.
var secret = rand.Text()

var (
	db       *pgxpool.Pool
	temporal client.Client
	keycloak string
	mailpit  string
	smtp     *gate
	app      *running
)

func TestMain(m *testing.M) {
	flag.Parse()
	if testing.Short() {
		fmt.Println("skipped: these tests need a container runtime")
		return
	}
	code, err := runWithStack(m)
	if err != nil {
		fmt.Fprintln(os.Stderr, "start what the service needs:", err)
		code = 1
	}
	os.Exit(code)
}

func runWithStack(m *testing.M) (code int, err error) {
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Minute)
	defer cancel()

	var (
		database *postgres.PostgresContainer
		others   [3]*testcontainers.DockerContainer
		errs     [4]error
		starting sync.WaitGroup
	)
	defer func() {
		var stopping sync.WaitGroup
		stopping.Go(func() { _ = testcontainers.TerminateContainer(database) })
		for _, c := range others {
			stopping.Go(func() { _ = testcontainers.TerminateContainer(c) })
		}
		stopping.Wait()
	}()
	starting.Go(func() { database, errs[0] = postgres.Run(ctx, postgresImage, postgres.BasicWaitStrategies()) })
	starting.Go(func() {
		others[0], errs[1] = testcontainers.Run(ctx, temporalImage,
			testcontainers.WithCmd("server", "start-dev", "--ip", "0.0.0.0"),
			testcontainers.WithExposedPorts("7233/tcp"),
			testcontainers.WithWaitStrategy(wait.ForListeningPort("7233/tcp")))
	})
	starting.Go(func() {
		others[1], errs[2] = testcontainers.Run(ctx, keycloakImage,
			testcontainers.WithCmd("start-dev", "--import-realm"),
			testcontainers.WithExposedPorts("8080/tcp"),
			testcontainers.WithEnv(map[string]string{
				"KC_BOOTSTRAP_ADMIN_USERNAME": "admin", "KC_BOOTSTRAP_ADMIN_PASSWORD": secret, "MC_NOTIFICATIONS_CLIENT_SECRET": secret,
				"MC_BUYER_PASSWORD": secret, "MC_OPERATOR_PASSWORD": secret, "MC_MERCHANT_PASSWORD": secret,
			}),
			testcontainers.WithFiles(testcontainers.ContainerFile{
				HostFilePath: realmFile, ContainerFilePath: "/opt/keycloak/data/import/micro-commerce-realm.json", FileMode: 0o644,
			}),
			testcontainers.WithWaitStrategyAndDeadline(3*time.Minute, wait.ForHTTP("/realms/micro-commerce").WithPort("8080/tcp")))
	})
	starting.Go(func() {
		others[2], errs[3] = testcontainers.Run(ctx, mailpitImage,
			testcontainers.WithExposedPorts("1025/tcp", "8025/tcp"),
			testcontainers.WithWaitStrategy(wait.ForHTTP("/readyz").WithPort("8025/tcp")))
	})
	starting.Wait()
	if err := errors.Join(errs[:]...); err != nil {
		return 0, err
	}

	address := func(c *testcontainers.DockerContainer, port, scheme string) string {
		endpoint, e := c.PortEndpoint(ctx, port, scheme)
		err = errors.Join(err, e)
		return endpoint
	}
	databaseURL, err := database.ConnectionString(ctx)
	temporalAddress := address(others[0], "7233/tcp", "")
	keycloak = address(others[1], "8080/tcp", "http")
	mailpit = address(others[2], "8025/tcp", "http")
	smtpAddress := address(others[2], "1025/tcp", "")
	if err != nil {
		return 0, err
	}
	if db, err = pgxpool.New(ctx, databaseURL); err != nil {
		return 0, err
	}
	defer db.Close()
	if temporal, err = client.Dial(client.Options{HostPort: temporalAddress}); err != nil {
		return 0, err
	}
	defer temporal.Close()
	if smtp, err = openGate(smtpAddress); err != nil {
		return 0, err
	}
	defer smtp.Close()

	// What the AppHost sets.
	for name, value := range map[string]string{
		"APP_API_TOKEN": sidecarToken, "DATABASE_URL": databaseURL, "TEMPORAL_ADDRESS": temporalAddress, "TEMPORAL_NAMESPACE": "default",
		"OIDC_AUTHORITY": keycloak + "/realms/micro-commerce", "OIDC_AUDIENCE": "micro-commerce-api",
		"KEYCLOAK_CLIENT_ID": "micro-commerce-notifications", "KEYCLOAK_CLIENT_SECRET": secret,
		"SMTP_HOST": "127.0.0.1", "SMTP_PORT": smtp.port(), "MAIL_FROM": "no-reply@micro-commerce.test", "WEB_URL": "http://localhost:5173",
	} {
		if err := os.Setenv(name, value); err != nil {
			return 0, err
		}
	}
	if app, err = startService(nil); err != nil {
		return 0, err
	}
	defer func() { err = errors.Join(err, app.stop()) }()
	if err := app.untilHealthy(); err != nil {
		return 0, err
	}
	return m.Run(), nil
}

// running is one copy of the service.
type running struct {
	url  string
	stop func() error
}

// startService starts a copy on a free port, with the real configuration file. change may alter what was read from it.
func startService(change func(*conf.Bootstrap)) (*running, error) {
	free, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return nil, err
	}
	address := free.Addr().String()
	_ = free.Close()
	if err := os.Setenv("PORT", address[strings.LastIndex(address, ":")+1:]); err != nil {
		return nil, err
	}
	c, err := conf.Load(config.WithSource(env.NewSource(), file.NewSource("../../configs")))
	if err != nil {
		return nil, err
	}
	if change != nil {
		change(c)
	}
	parts, cleanup, err := newApp(context.Background(), c)
	if err != nil {
		return nil, err
	}
	ended := make(chan error, 1)
	go func() { ended <- parts.Run() }()
	return &running{url: "http://" + address, stop: sync.OnceValue(func() error {
		defer cleanup()
		if err := parts.Stop(); err != nil {
			return err
		}
		return <-ended
	})}, nil
}

func (r *running) health(path string) int {
	resp, err := limited.Get(r.url + path)
	if err != nil {
		return 0
	}
	_ = resp.Body.Close()
	return resp.StatusCode
}

func (r *running) untilHealthy() error {
	for deadline := time.Now().Add(patience); time.Now().Before(deadline); time.Sleep(100 * time.Millisecond) {
		if r.health("/health") == http.StatusOK {
			return nil
		}
	}
	return errors.New("the service didn't become healthy")
}

// gate stands between the service and Mailpit, and can be shut to play an outage.
type gate struct {
	net.Listener
	shut atomic.Bool
	// refused counts the connections that found it shut.
	refused atomic.Int32
}

func openGate(target string) (*gate, error) {
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return nil, err
	}
	g := &gate{Listener: listener}
	go func() {
		for {
			conn, err := listener.Accept()
			if err != nil {
				return
			}
			if g.shut.Load() {
				g.refused.Add(1)
				_ = conn.Close()
				continue
			}
			go forward(conn, target)
		}
	}()
	return g, nil
}

func (g *gate) port() string {
	_, port, _ := net.SplitHostPort(g.Addr().String())
	return port
}

func forward(conn net.Conn, target string) {
	defer conn.Close()
	server, err := net.Dial("tcp", target)
	if err != nil {
		return
	}
	defer server.Close()
	go func() { _, _ = io.Copy(server, conn) }()
	_, _ = io.Copy(conn, server)
}

// account is one that signs in with the real Keycloak.
type account struct {
	id    uuid.UUID
	email string
}

// newAccount has a verified address, unless change says otherwise.
func newAccount(t *testing.T, change ...func(user map[string]any)) account {
	t.Helper()
	name := "go-" + strings.ToLower(rand.Text())
	user := map[string]any{
		"username": name, "email": name + "@micro-commerce.test", "emailVerified": true, "enabled": true, "firstName": "Test", "lastName": "Account",
		"credentials": []map[string]any{{"type": "password", "value": secret, "temporary": false}},
	}
	for _, c := range change {
		c(user)
	}
	admin := signIn(t, "master", url.Values{"grant_type": {"password"}, "client_id": {"admin-cli"}, "username": {"admin"}, "password": {secret}})
	body, err := json.Marshal(user)
	if err != nil {
		t.Fatal(err)
	}
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodPost, keycloak+"/admin/realms/micro-commerce/users", bytes.NewReader(body))
	r.Header.Set("Authorization", "Bearer "+admin)
	r.Header.Set("Content-Type", "application/json")
	resp := do(t, r)
	if resp.StatusCode != http.StatusCreated {
		t.Fatalf("create an Account: got %d", resp.StatusCode)
	}
	location := resp.Header.Get("Location")
	id, err := uuid.Parse(location[strings.LastIndex(location, "/")+1:])
	if err != nil {
		t.Fatal(err)
	}
	return account{id: id, email: name + "@micro-commerce.test"}
}

func (a account) token(t *testing.T) string {
	t.Helper()
	name, _, _ := strings.Cut(a.email, "@")
	return signIn(t, "micro-commerce", url.Values{"grant_type": {"password"}, "client_id": {"micro-commerce-tests"}, "username": {name}, "password": {secret}})
}

func signIn(t *testing.T, realm string, form url.Values) string {
	t.Helper()
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodPost, keycloak+"/realms/"+realm+"/protocol/openid-connect/token", strings.NewReader(form.Encode()))
	r.Header.Set("Content-Type", "application/x-www-form-urlencoded")
	resp := do(t, r)
	var got struct {
		Token string `json:"access_token"`
	}
	if err := json.Unmarshal(resp.body, &got); err != nil || got.Token == "" {
		t.Fatalf("sign in to %s: got %d", realm, resp.StatusCode)
	}
	return got.Token
}

type response struct {
	*http.Response
	body []byte
}

// limited fails a test that gets a stream where it expects an answer, instead of waiting for the end.
var limited = &http.Client{Timeout: 10 * time.Second}

func do(t *testing.T, r *http.Request) response {
	t.Helper()
	resp, err := limited.Do(r)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	body, err := io.ReadAll(resp.Body)
	if err != nil {
		t.Fatal(err)
	}
	return response{resp, body}
}

// call calls the API as the holder of a token; "" for nobody.
func call(t *testing.T, method, path, token, body string) response {
	t.Helper()
	r, _ := http.NewRequestWithContext(t.Context(), method, app.url+path, strings.NewReader(body))
	if token != "" {
		r.Header.Set("Authorization", "Bearer "+token)
	}
	return do(t, r)
}

func (r response) want(t *testing.T, status int) response {
	t.Helper()
	if r.StatusCode != status {
		t.Fatalf("%s %s: got %d, want %d: %s", r.Request.Method, r.Request.URL.Path, r.StatusCode, status, r.body)
	}
	if status >= 400 && r.Header.Get("Content-Type") != "application/problem+json" {
		t.Errorf("an error without problem details: %q", r.Header.Get("Content-Type"))
	}
	return r
}

// deliver hands the service an event as its Dapr sidecar does, and returns what the sidecar is told.
func deliver(t *testing.T, kind string, to account, eventID string, fields map[string]any) string {
	t.Helper()
	event := map[string]any{"eventId": eventID, "accountId": to.id}
	for name, value := range fields {
		event[name] = value
	}
	body, err := json.Marshal(map[string]any{"specversion": "1.0", "data": event})
	if err != nil {
		t.Fatal(err)
	}
	return deliverRaw(t, kind, string(body))
}

func deliverRaw(t *testing.T, kind, body string) string {
	t.Helper()
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodPost, app.url+"/dapr/events/"+kind, strings.NewReader(body))
	r.Header.Set("dapr-api-token", sidecarToken)
	var got struct{ Status string }
	if err := json.Unmarshal(do(t, r).want(t, http.StatusOK).body, &got); err != nil {
		t.Fatal(err)
	}
	return got.Status
}

type notification struct {
	ID, Kind, Title, Text, Link string
	ReadAt                      *time.Time
}

type page struct {
	Items                                   []notification
	TotalCount, UnreadCount, Page, PageSize int
}

func list(t *testing.T, token, query string) page {
	t.Helper()
	var got page
	if err := json.Unmarshal(call(t, http.MethodGet, "/api/notifications"+query, token, "").want(t, http.StatusOK).body, &got); err != nil {
		t.Fatal(err)
	}
	return got
}

// only returns the Account's one Notification.
func only(t *testing.T, token string) notification {
	t.Helper()
	got := list(t, token, "")
	if got.TotalCount != 1 || len(got.Items) != 1 {
		t.Fatalf("got %d Notifications, want 1: %+v", got.TotalCount, got.Items)
	}
	return got.Items[0]
}

// emailed waits until the service is done with the email of a Notification, whether it sent one or not.
func emailed(t *testing.T, id string) {
	t.Helper()
	ctx, cancel := context.WithTimeout(t.Context(), patience)
	defer cancel()
	if err := temporal.GetWorkflow(ctx, "notification-email-"+id, "").Get(ctx, nil); err != nil {
		t.Fatal(err)
	}
}

type email struct {
	ID, MessageID, Subject, Text, HTML string
	Bcc                                []struct{ Address string }
}

// inbox returns what Mailpit caught for an Account.
func inbox(t *testing.T, a account) []email {
	t.Helper()
	get := func(path string, into any) {
		r, _ := http.NewRequestWithContext(t.Context(), http.MethodGet, mailpit+path, nil)
		if resp := do(t, r); resp.StatusCode != http.StatusOK || json.Unmarshal(resp.body, into) != nil {
			t.Fatalf("%s: got %d", path, resp.StatusCode)
		}
	}
	var found struct{ Messages []email }
	get("/api/v1/search?query="+url.QueryEscape("to:"+a.email), &found)
	for i := range found.Messages {
		get("/api/v1/message/"+found.Messages[i].ID, &found.Messages[i])
	}
	return found.Messages
}

func eventually(t *testing.T, what string, done func() bool) {
	t.Helper()
	for deadline := time.Now().Add(patience); time.Now().Before(deadline); time.Sleep(50 * time.Millisecond) {
		if done() {
			return
		}
	}
	t.Fatalf("%s: it didn't happen", what)
}
