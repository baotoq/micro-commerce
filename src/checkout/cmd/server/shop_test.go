package main

import (
	"context"
	"encoding/json"
	"io"
	"maps"
	"net"
	"net/http"
	"net/http/httptest"
	"path"
	"slices"
	"strings"
	"sync"
	"testing"
	"time"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/metadata"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/types/known/timestamppb"

	cart "github.com/baotoq/micro-commerce/checkout/internal/contracts/cart/v1"
	catalog "github.com/baotoq/micro-commerce/checkout/internal/contracts/catalog/v1"
	inventory "github.com/baotoq/micro-commerce/checkout/internal/contracts/inventory/v1"
	payment "github.com/baotoq/micro-commerce/checkout/internal/contracts/payment/v1"
)

// fakeShop plays the services that Checkout calls, over real gRPC, and the Dapr sidecar. What each remembers is keyed by ID,
// so the tests can share it.
type fakeShop struct {
	cart.UnimplementedCartServiceServer
	catalog.UnimplementedCatalogServiceServer
	inventory.UnimplementedInventoryServiceServer
	payment.UnimplementedPaymentServiceServer

	grpc    *grpc.Server
	address string
	sidecar *httptest.Server

	mu       sync.Mutex
	carts    map[string][]*cart.CartLine
	products map[string]*catalog.Product
	stock    map[string]int32
	holds    map[string]*hold
	payments map[string]*money
	events   []event
	// refuse names the calls that fail for an Account's or a Product's ID that is in the request.
	refuse map[string]string
}

type hold struct {
	lines []*inventory.ReserveLine
	state string
	until time.Time
}

type money struct {
	amount           int64
	deadline         time.Time
	paidAt           *time.Time
	closed, refunded bool
}

type event struct {
	topic string
	id    string // of the CloudEvent, as is the type
	kind  string
	data  map[string]any
}

func (e event) isCloudEvent(t *testing.T, id, kind string) {
	t.Helper()
	if e.id != id || e.kind != kind {
		t.Errorf("the CloudEvent is %q of type %q", e.id, e.kind)
	}
}

const servicesToken = "services"

func newFakeShop() (*fakeShop, error) {
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return nil, err
	}
	s := &fakeShop{
		address: listener.Addr().String(), carts: map[string][]*cart.CartLine{}, products: map[string]*catalog.Product{}, stock: map[string]int32{},
		holds: map[string]*hold{}, payments: map[string]*money{}, refuse: map[string]string{},
	}
	s.grpc = grpc.NewServer(grpc.UnaryInterceptor(s.guard))
	cart.RegisterCartServiceServer(s.grpc, s)
	catalog.RegisterCatalogServiceServer(s.grpc, s)
	inventory.RegisterInventoryServiceServer(s.grpc, s)
	payment.RegisterPaymentServiceServer(s.grpc, s)
	go func() { _ = s.grpc.Serve(listener) }()

	s.sidecar = httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		body, _ := io.ReadAll(r.Body)
		var data map[string]any
		if json.Unmarshal(body, &data) != nil || !strings.HasPrefix(r.URL.Path, "/v1.0/publish/pubsub/") {
			http.Error(w, "unexpected", http.StatusBadRequest)
			return
		}
		s.mu.Lock()
		defer s.mu.Unlock()
		attributes := r.URL.Query()
		s.events = append(s.events, event{
			topic: path.Base(r.URL.Path), id: attributes.Get("metadata.cloudevent.id"), kind: attributes.Get("metadata.cloudevent.type"), data: data,
		})
		w.WriteHeader(http.StatusNoContent)
	}))
	return s, nil
}

func (s *fakeShop) close() {
	s.grpc.Stop()
	s.sidecar.Close()
}

func (s *fakeShop) guard(ctx context.Context, request any, info *grpc.UnaryServerInfo, handle grpc.UnaryHandler) (any, error) {
	from, _ := metadata.FromIncomingContext(ctx)
	if !slices.Equal(from.Get("authorization"), []string{"Bearer " + servicesToken}) {
		return nil, status.Error(codes.Unauthenticated, "no token")
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	if about, away := s.refuse[path.Base(info.FullMethod)]; away {
		if body, _ := json.Marshal(request); strings.Contains(string(body), about) {
			return nil, status.Error(codes.Unavailable, "away")
		}
	}
	return handle(ctx, request)
}

func (s *fakeShop) GetCart(_ context.Context, r *cart.GetCartRequest) (*cart.GetCartResponse, error) {
	return &cart.GetCartResponse{Lines: slices.Clone(s.carts[r.AccountId])}, nil
}

func (s *fakeShop) RemovePurchase(_ context.Context, r *cart.RemovePurchaseRequest) (*cart.RemovePurchaseResponse, error) {
	s.carts[r.AccountId] = slices.DeleteFunc(s.carts[r.AccountId], func(l *cart.CartLine) bool {
		return slices.ContainsFunc(r.Lines, func(bought *cart.CartLine) bool { return bought.ProductId == l.ProductId })
	})
	return &cart.RemovePurchaseResponse{}, nil
}

func (s *fakeShop) GetProducts(_ context.Context, r *catalog.GetProductsRequest) (*catalog.GetProductsResponse, error) {
	response := &catalog.GetProductsResponse{}
	for _, id := range r.ProductIds {
		if p, ok := s.products[id]; ok {
			response.Products = append(response.Products, p)
		}
	}
	return response, nil
}

func (s *fakeShop) Reserve(_ context.Context, r *inventory.ReserveRequest) (*inventory.ReserveResponse, error) {
	response := &inventory.ReserveResponse{}
	for _, l := range r.Lines {
		if left := s.available(l.ProductId); left < l.Quantity {
			response.Shortfalls = append(response.Shortfalls, &inventory.Shortfall{ProductId: l.ProductId, Availability: left})
		}
	}
	if len(response.Shortfalls) == 0 {
		s.holds[r.OrderId] = &hold{lines: r.Lines, state: "held", until: r.HoldUntil.AsTime()}
	}
	return response, nil
}

func (s *fakeShop) available(product string) int32 {
	left := s.stock[product]
	for h := range maps.Values(s.holds) {
		for _, l := range h.lines {
			if h.state != "released" && l.ProductId == product {
				left -= l.Quantity
			}
		}
	}
	return left
}

func (s *fakeShop) Keep(_ context.Context, r *inventory.KeepRequest) (*inventory.KeepResponse, error) {
	if h := s.holds[r.OrderId]; h != nil && h.state == "held" {
		h.until = r.HoldUntil.AsTime()
	}
	return &inventory.KeepResponse{}, nil
}

func (s *fakeShop) Release(_ context.Context, r *inventory.ReleaseRequest) (*inventory.ReleaseResponse, error) {
	if h := s.holds[r.OrderId]; h != nil && h.state == "held" {
		h.state = "released"
	}
	return &inventory.ReleaseResponse{}, nil
}

func (s *fakeShop) Consume(_ context.Context, r *inventory.ConsumeRequest) (*inventory.ConsumeResponse, error) {
	if h := s.holds[r.OrderId]; h != nil && h.state == "held" {
		h.state = "consumed"
	}
	return &inventory.ConsumeResponse{}, nil
}

func (s *fakeShop) OpenPayment(_ context.Context, r *payment.OpenPaymentRequest) (*payment.OpenPaymentResponse, error) {
	if s.payments[r.OrderId] == nil {
		s.payments[r.OrderId] = &money{amount: r.Amount, deadline: r.Deadline.AsTime()}
	}
	return &payment.OpenPaymentResponse{}, nil
}

func (s *fakeShop) ClosePayment(_ context.Context, r *payment.ClosePaymentRequest) (*payment.ClosePaymentResponse, error) {
	m := s.payments[r.OrderId]
	if m == nil {
		return nil, status.Error(codes.NotFound, "never opened")
	}
	if m.paidAt != nil {
		return &payment.ClosePaymentResponse{PaidAt: timestamppb.New(*m.paidAt)}, nil
	}
	m.closed = true
	return &payment.ClosePaymentResponse{}, nil
}

func (s *fakeShop) RefundPayment(_ context.Context, r *payment.RefundPaymentRequest) (*payment.RefundPaymentResponse, error) {
	if m := s.payments[r.OrderId]; m != nil {
		m.refunded = true
	}
	return &payment.RefundPaymentResponse{RefundId: "r1"}, nil
}

// look reads or changes what the services remember.
func look[T any](s *fakeShop, at func() T) T {
	s.mu.Lock()
	defer s.mu.Unlock()
	return at()
}

func (s *fakeShop) holdOf(order string) string {
	return look(s, func() string {
		if h := s.holds[order]; h != nil {
			return h.state
		}
		return ""
	})
}

func (s *fakeShop) paymentOf(order string) money {
	return look(s, func() money {
		if m := s.payments[order]; m != nil {
			return *m
		}
		return money{}
	})
}

// told returns the events of a topic about an Order.
func (s *fakeShop) told(topic, order string) []event {
	return look(s, func() (found []event) {
		for _, e := range s.events {
			if e.topic == topic && e.data["orderId"] == order {
				found = append(found, e)
			}
		}
		return found
	})
}

// failFor makes a call fail when the request has the ID in it. Call what it returns to end that.
func (s *fakeShop) failFor(call, id string) func() {
	look(s, func() any { s.refuse[call] = id; return nil })
	return func() { look(s, func() any { delete(s.refuse, call); return nil }) }
}
