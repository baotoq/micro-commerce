package data

import (
	"context"
	"net"
	"testing"
	"time"

	"github.com/google/uuid"
	"google.golang.org/grpc"

	"github.com/baotoq/micro-commerce/checkout/internal/conf"
	inventory "github.com/baotoq/micro-commerce/checkout/internal/contracts/inventory/v1"
)

type stockServer struct {
	inventory.UnimplementedInventoryServiceServer
}

func (stockServer) Release(context.Context, *inventory.ReleaseRequest) (*inventory.ReleaseResponse, error) {
	return &inventory.ReleaseResponse{}, nil
}

// serve plays Inventory until the function it returns is called.
func serve(t *testing.T, address string) (listensOn string, crash func()) {
	t.Helper()
	listener, err := new(net.ListenConfig).Listen(t.Context(), "tcp", address)
	if err != nil {
		t.Fatal(err)
	}
	server := grpc.NewServer()
	inventory.RegisterInventoryServiceServer(server, stockServer{})
	go func() { _ = server.Serve(listener) }()
	t.Cleanup(server.Stop)
	return listener.Addr().String(), server.Stop
}

// It takes real seconds, because gRPC's pauses grow with the length of the outage.
func TestAServiceThatWasAwayIsSoonFoundAgain(t *testing.T) {
	if testing.Short() {
		t.Skip("waits for an outage")
	}
	t.Parallel()
	address, crash := serve(t, "127.0.0.1:0")
	service := &conf.Data_Service{Address: address}
	services, err := Dial(t.Context(), &conf.Data{Cart: service, Catalog: service, Inventory: service, Payment: service})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(services.Close)
	call := func() error { return services.Stock.Release(t.Context(), uuid.New()) }
	if err := call(); err != nil {
		t.Fatal(err)
	}

	crash()
	for end := time.Now().Add(17 * time.Second); time.Now().Before(end); time.Sleep(100 * time.Millisecond) {
		if call() == nil {
			t.Fatal("it isn't away")
		}
	}
	serve(t, address)

	back := time.Now()
	for call() != nil {
		if time.Since(back) > 4*time.Second {
			t.Fatal("it is back, but its calls still fail")
		}
		time.Sleep(50 * time.Millisecond)
	}
}
