package service

import (
	nethttp "net/http"
	"os"
	"reflect"
	"slices"
	"strings"
	"testing"

	"github.com/go-kratos/kratos/v3/transport/http"
	"github.com/google/uuid"
	"github.com/swaggest/jsonschema-go"
	"github.com/swaggest/openapi-go"
	"github.com/swaggest/openapi-go/openapi31"

	"github.com/baotoq/micro-commerce/checkout/internal/biz"
)

//go:generate env UPDATE_OPENAPI=1 go test -run ^TestOpenAPI$ .

const openAPIFile = "../../openapi.yaml"

// problem is what web.EncodeError sends, with what problemOf adds to some.
type problem struct {
	Status  int                 `json:"status"`
	Title   string              `json:"title"`
	Type    string              `json:"type,omitempty" description:"Tells conflicts apart. It is left out when the status says enough."`
	Errors  map[string][]string `json:"errors,omitempty" description:"What is wrong with each field."`
	OrderID *uuid.UUID          `json:"orderId,omitempty" description:"With order-open: the Order that awaits payment."`
	Lines   []biz.LineProblem   `json:"lines,omitempty" description:"With cart-lines-not-buyable."`
}

type ofPage struct {
	Page     int `query:"page" minimum:"1" default:"1"`
	PageSize int `query:"pageSize" minimum:"1" default:"20" description:"At most 100: a larger page is cut."`
}

type ofPageAndStatus struct {
	ofPage
	Status biz.Status `query:"status"`
}

type ofOrder struct {
	ID uuid.UUID `path:"id"`
}

type operation struct {
	method, path, name, summary string
	request, response           any
	status                      int
	refusals                    map[int]string
}

var operations = []operation{
	{
		nethttp.MethodPost, "/api/orders", "placeOrder", "Place an Order for what is in the Cart", new(placing), new(order), nethttp.StatusCreated,
		map[int]string{
			nethttp.StatusBadRequest:         "The Delivery Address or the expected total is invalid.",
			nethttp.StatusConflict:           "cart-empty, order-total-changed, order-open or cart-lines-not-buyable",
			nethttp.StatusServiceUnavailable: "order-unavailable: another service is away.",
		},
	},
	{
		nethttp.MethodGet, "/api/orders", "listOwnOrders", "The Buyer's own Orders, newest first", new(ofPage), new(page), nethttp.StatusOK,
		map[int]string{nethttp.StatusBadRequest: "page or pageSize is invalid."},
	},
	{
		nethttp.MethodGet, "/api/orders/{id}", "getOwnOrder", "One of the Buyer's own Orders", new(ofOrder), new(order), nethttp.StatusOK,
		map[int]string{nethttp.StatusNotFound: "The Buyer has no such Order."},
	},
	{
		nethttp.MethodGet, "/api/admin/orders", "listAllOrders", "Everyone's Orders, newest first", new(ofPageAndStatus), new(page), nethttp.StatusOK,
		map[int]string{nethttp.StatusBadRequest: "page, pageSize or status is invalid.", nethttp.StatusForbidden: "Not an Admin."},
	},
	{
		nethttp.MethodPost, "/api/admin/orders/{id}/deliver", "deliverOrder", "Mark a Paid Order as Delivered", new(ofOrder), new(order), nethttp.StatusOK,
		map[int]string{
			nethttp.StatusForbidden: "Not an Admin.",
			nethttp.StatusNotFound:  "No such Order.",
			nethttp.StatusConflict:  "order-not-paid",
		},
	},
}

// openapi.yaml describes the service to whoever calls it over HTTP. `go generate ./...` writes it again after a change.
func TestOpenAPI(t *testing.T) {
	described, err := describe()
	if err != nil {
		t.Fatal(err)
	}
	if os.Getenv("UPDATE_OPENAPI") == "1" {
		if err := os.WriteFile(openAPIFile, described, 0o600); err != nil {
			t.Fatal(err)
		}
	}
	committed, err := os.ReadFile(openAPIFile)
	if err != nil {
		t.Fatal(err)
	}
	if string(committed) != string(described) {
		t.Error("openapi.yaml no longer describes the service. Run `go generate ./...` in src/checkout and commit it.")
	}
}

func TestEveryRouteIsDescribed(t *testing.T) {
	var served, described []string
	srv := http.NewServer()
	NewOrders(nil).Register(srv.Route("/api"))
	if err := srv.WalkRoute(func(r http.RouteInfo) error {
		served = append(served, r.Method+" "+r.Path)
		return nil
	}); err != nil {
		t.Fatal(err)
	}
	for _, o := range operations {
		described = append(described, o.method+" "+o.path)
	}
	slices.Sort(served)
	slices.Sort(described)
	if !slices.Equal(served, described) {
		t.Errorf("served %q, but described %q", served, described)
	}
}

func describe() ([]byte, error) {
	r := openapi31.NewReflector()
	r.Spec.Info.WithTitle("Checkout").WithVersion("1.0.0")
	r.Spec.SetHTTPBearerTokenSecurity("bearer", "JWT", "An access token of the identity provider.")
	r.AddTypeMapping(uuid.UUID{}, new(jsonschema.Schema).WithType(jsonschema.String.Type()).WithFormat("uuid"))
	r.DefaultOptions = append(r.DefaultOptions,
		jsonschema.InterceptDefName(func(t reflect.Type, _ string) string {
			return strings.ToUpper(t.Name()[:1]) + t.Name()[1:]
		}),
		// The lists in a response are never null, although Go could make them so.
		jsonschema.InterceptNullability(func(p jsonschema.InterceptNullabilityParams) {
			if p.Type.Kind() == reflect.Slice {
				p.Schema.RemoveType(jsonschema.Null)
			}
		}),
		// Go writes every field that isn't marked omitempty.
		jsonschema.InterceptProp(func(p jsonschema.InterceptPropParams) error {
			if tag := p.Field.Tag.Get("json"); p.Processed && tag != "" && !strings.Contains(tag, "omitempty") {
				p.ParentSchema.Required = append(p.ParentSchema.Required, p.Name)
			}
			return nil
		}))
	for _, o := range operations {
		c, err := r.NewOperationContext(o.method, o.path)
		if err != nil {
			return nil, err
		}
		c.SetID(o.name)
		c.SetSummary(o.summary)
		c.AddSecurity("bearer")
		c.AddReqStructure(o.request, openapi.WithCustomize(func(part openapi.ContentOrReference) {
			if body, ok := part.(*openapi31.RequestBodyOrReference); ok {
				body.RequestBodyEns().WithRequired(true)
			}
		}))
		c.AddRespStructure(o.response, openapi.WithHTTPStatus(o.status))
		refuse := func(what string, status openapi.ContentOption) {
			c.AddRespStructure(new(problem), openapi.WithContentType("application/problem+json"), status, func(u *openapi.ContentUnit) { u.Description = what })
		}
		refuse("Not signed in.", openapi.WithHTTPStatus(nethttp.StatusUnauthorized))
		for status, what := range o.refusals {
			refuse(what, openapi.WithHTTPStatus(status))
		}
		refuse("Something went wrong.", func(u *openapi.ContentUnit) { u.IsDefault = true })
		if err := r.AddOperation(c); err != nil {
			return nil, err
		}
	}
	return r.Spec.MarshalYAML()
}
