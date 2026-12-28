package main

import (
	"context"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"net/http"
	"os"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/google/uuid"
	"github.com/testcontainers/testcontainers-go"
	"github.com/testcontainers/testcontainers-go/modules/postgres"
	"github.com/testcontainers/testcontainers-go/wait"
	"go.temporal.io/sdk/client"
	"google.golang.org/protobuf/types/known/durationpb"

	"github.com/baotoq/micro-commerce/chassis/config"
	"github.com/baotoq/micro-commerce/chassis/testkit"
	"github.com/baotoq/micro-commerce/checkout/internal/conf"
	cart "github.com/baotoq/micro-commerce/checkout/internal/contracts/cart/v1"
	catalog "github.com/baotoq/micro-commerce/checkout/internal/contracts/catalog/v1"
)

// The tests of this package run the whole service, put together as in production, on the real PostgreSQL and Temporal. The
// other services are played over real gRPC. Each test makes Accounts and Products of its own. The images are the AppHost's.
const (
	postgresImage = "postgres:18-alpine"
	temporalImage = "temporalio/temporal:1.11.0"
	sidecarToken  = "sidecar"
	quickWindow   = 2 * time.Second
)

var (
	temporal client.Client
	issuer   *testkit.Issuer
	shop     *fakeShop
	// app has the usual payment window, and quick one that closes almost at once.
	app, quick *testkit.Service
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
		workflow *testcontainers.DockerContainer
		errs     [2]error
		starting sync.WaitGroup
	)
	defer func() {
		_ = testcontainers.TerminateContainer(database)
		_ = testcontainers.TerminateContainer(workflow)
	}()
	starting.Go(func() { database, errs[0] = postgres.Run(ctx, postgresImage, postgres.BasicWaitStrategies()) })
	starting.Go(func() {
		workflow, errs[1] = testcontainers.Run(ctx, temporalImage,
			testcontainers.WithCmd("server", "start-dev", "--ip", "0.0.0.0"),
			testcontainers.WithExposedPorts("7233/tcp"),
			testcontainers.WithWaitStrategy(wait.ForListeningPort("7233/tcp")))
	})
	starting.Wait()
	if err := errors.Join(errs[:]...); err != nil {
		return 0, err
	}
	databaseURL, err := database.ConnectionString(ctx)
	if err != nil {
		return 0, err
	}
	temporalAddress, err := workflow.PortEndpoint(ctx, "7233/tcp", "")
	if err != nil {
		return 0, err
	}
	if temporal, err = client.Dial(client.Options{HostPort: temporalAddress}); err != nil {
		return 0, err
	}
	defer temporal.Close()
	if issuer, err = testkit.NewIssuer(); err != nil {
		return 0, err
	}
	defer issuer.Close()
	if shop, err = newFakeShop(); err != nil {
		return 0, err
	}
	defer shop.close()

	// What the AppHost sets.
	environment := map[string]string{
		"APP_API_TOKEN": sidecarToken, "DATABASE_URL": databaseURL, "TEMPORAL_ADDRESS": temporalAddress, "TEMPORAL_NAMESPACE": "default",
		"OIDC_AUTHORITY": issuer.Authority(), "OIDC_AUDIENCE": testkit.Audience,
		"DAPR_HTTP_PORT": shop.sidecar.URL[strings.LastIndex(shop.sidecar.URL, ":")+1:],
	}
	for _, service := range []string{"CART", "CATALOG", "INVENTORY", "PAYMENT"} {
		environment[service+"_ADDRESS"], environment[service+"_TOKEN"] = shop.address, servicesToken
	}
	for name, value := range environment {
		if err := os.Setenv(name, value); err != nil {
			return 0, err
		}
	}
	for _, service := range []struct {
		into   **testkit.Service
		window time.Duration
	}{{&app, 0}, {&quick, quickWindow}} {
		if *service.into, err = startService(ctx, service.window); err != nil {
			return 0, err
		}
		defer func() { err = errors.Join(err, (*service.into).Stop()) }()
	}
	if err := errors.Join(app.UntilHealthy(), quick.UntilHealthy()); err != nil {
		return 0, err
	}
	return m.Run(), nil
}

// startService starts a copy on a free port, with the real configuration file. A window of 0 leaves the payment window as it is.
func startService(ctx context.Context, window time.Duration) (*testkit.Service, error) {
	port, err := testkit.FreePort(ctx)
	if err != nil {
		return nil, err
	}
	if err := os.Setenv("PORT", port); err != nil {
		return nil, err
	}
	c := &conf.Bootstrap{}
	if err := config.Load("../../configs", c); err != nil {
		return nil, err
	}
	if window > 0 {
		c.Orders.PaymentWindow = durationpb.New(window)
	}
	parts, cleanup, err := newApp(context.WithoutCancel(ctx), c)
	if err != nil {
		return nil, err
	}
	return testkit.Run(parts, cleanup, port), nil
}

type buyer struct {
	id    string
	token string
}

func newBuyer(t *testing.T, roles ...string) buyer {
	t.Helper()
	id := uuid.New()
	token, err := issuer.Sign(issuer.Claims(id, time.Now().Add(time.Hour)), roles...)
	if err != nil {
		t.Fatal(err)
	}
	return buyer{id: id.String(), token: token}
}

func newAdmin(t *testing.T) buyer {
	t.Helper()
	return newBuyer(t, "admin")
}

func newProduct(price int64, stock int32) string {
	id := uuid.NewString()
	look(shop, func() any {
		shop.products[id] = &catalog.Product{Id: id, Name: "Mug " + id[:4], Price: price}
		shop.stock[id] = stock
		return nil
	})
	return id
}

func (b buyer) wants(product string, quantity int32) buyer {
	look(shop, func() any {
		shop.carts[b.id] = append(shop.carts[b.id], &cart.CartLine{ProductId: product, Quantity: quantity})
		return nil
	})
	return b
}

func (b buyer) cart() int { return look(shop, func() int { return len(shop.carts[b.id]) }) }

type order struct {
	ID, Status          string
	Total               int64
	PlacedAt, ExpiresAt time.Time
	PaidAt, DeliveredAt *time.Time
	ItemsTotal          int64
	ShippingFee         int64
	DeliveryAddress     map[string]string
	Lines               []struct {
		ProductID, ProductName string
		UnitPrice              int64
		Quantity               int32
	}
}

type problem struct {
	Type, OrderID string
	Lines         []struct {
		ProductID, Reason string
		Availability      *int32
	}
	Errors map[string][]string
}

// named returns "product reason availability" of each line that can't be bought.
func (p problem) named() (lines []string) {
	for _, l := range p.Lines {
		line := l.ProductID + " " + l.Reason
		if l.Availability != nil {
			line += fmt.Sprintf(" %d", *l.Availability)
		}
		lines = append(lines, line)
	}
	return lines
}

func address() map[string]string {
	return map[string]string{"recipientName": "Bea Buyer", "phone": "0901 234 567", "street": "12 Lê Lợi", "ward": "Bến Thành", "province": "Hồ Chí Minh"}
}

func (b buyer) tryToPlace(t *testing.T, at *testkit.Service, total int64) testkit.Response {
	t.Helper()
	body, err := json.Marshal(map[string]any{"deliveryAddress": address(), "expectedTotal": total})
	if err != nil {
		t.Fatal(err)
	}
	return testkit.Call(t, http.MethodPost, at.URL+"/api/orders", b.token, string(body))
}

func (b buyer) places(t *testing.T, at *testkit.Service, total int64) order {
	t.Helper()
	return testkit.Read[order](t, b.tryToPlace(t, at, total).Want(t, http.StatusCreated))
}

func (b buyer) order(t *testing.T, id string) order {
	t.Helper()
	return testkit.Read[order](t, testkit.Call(t, http.MethodGet, app.URL+"/api/orders/"+id, b.token, "").Want(t, http.StatusOK))
}

func (b buyer) waitFor(t *testing.T, id, status string) order {
	t.Helper()
	var o order
	testkit.Eventually(t, "the Order is "+status, func() bool { o = b.order(t, id); return o.Status == status })
	return o
}

// paid delivers Payment's news as the Dapr sidecar does, and returns what the sidecar is told.
func paid(t *testing.T, body string) string {
	t.Helper()
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodPost, app.URL+"/dapr/events/payment-succeeded", strings.NewReader(body))
	r.Header.Set("dapr-api-token", sidecarToken)
	return testkit.Read[struct{ Status string }](t, testkit.Do(t, r).Want(t, http.StatusOK)).Status
}

func news(order string, at time.Time) string {
	return fmt.Sprintf(`{"specversion":"1.0","data":{"eventId":"e","orderId":%q,"amount":1,"paidAt":%q}}`, order, at.Format(time.RFC3339Nano))
}
