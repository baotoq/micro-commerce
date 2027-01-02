package main

import (
	"net/http"
	"slices"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/google/uuid"
	"go.temporal.io/api/enums/v1"

	"github.com/baotoq/micro-commerce/chassis/testkit"
)

const shipping = 30_000

// 042 scenarios 1 and 6
func TestAPurchaseFromTheCartToTheDoor(t *testing.T) {
	mug, bowl := newProduct(120_000, 5), newProduct(240_000, 5)
	b := newBuyer(t).wants(mug, 2).wants(bowl, 1)

	o := b.places(t, app, 2*120_000+240_000+shipping)

	if o.Status != "AwaitingPayment" || o.ItemsTotal != 480_000 || o.ShippingFee != shipping || o.Total != 510_000 || o.ExpiresAt.Sub(o.PlacedAt) != 15*time.Minute {
		t.Errorf("got %+v", o)
	}
	if o.DeliveryAddress["recipientName"] != "Bea Buyer" || len(o.Lines) != 2 || o.Lines[0].ProductID != mug || o.Lines[0].Quantity != 2 || o.Lines[1].UnitPrice != 240_000 {
		t.Errorf("got %+v", o)
	}
	if b.cart() != 0 || shop.holdOf(o.ID) != "held" {
		t.Errorf("the Cart has %d lines, and the stock is %q", b.cart(), shop.holdOf(o.ID))
	}
	testkit.Eventually(t, "Payment knows the Order", func() bool { return shop.paymentOf(o.ID).amount == o.Total })
	if deadline := shop.paymentOf(o.ID).deadline; !deadline.Equal(o.ExpiresAt) {
		t.Errorf("it can be paid until %s", deadline)
	}

	testkit.Eventually(t, "its stock is kept for as long as an outage may last", func() bool {
		return look(shop, func() bool { return shop.holds[o.ID].until.After(o.ExpiresAt.Add(time.Hour)) })
	})

	at := time.Now().UTC().Truncate(time.Millisecond)
	if first, again := paid(t, news(o.ID, at)), paid(t, news(o.ID, at)); first != "SUCCESS" || again != "SUCCESS" {
		t.Errorf("the sidecar was told %q and %q", first, again)
	}
	if o = b.order(t, o.ID); o.Status != "Paid" || !o.PaidAt.Equal(at) {
		t.Errorf("got %+v", o)
	}
	testkit.Eventually(t, "the Buyer is told that it is paid", func() bool { return len(shop.told("order-paid", o.ID)) > 0 })
	event := shop.told("order-paid", o.ID)[0]
	data := event.data
	if data["eventId"] != "order-paid:"+o.ID || data["accountId"] != b.id || data["total"] != float64(o.Total) || data["paidAt"] == nil {
		t.Errorf("got %v", data)
	}
	event.isCloudEvent(t, "order-paid:"+o.ID, "microcommerce.checkout.v1.order-paid")
	if shop.holdOf(o.ID) != "consumed" {
		t.Errorf("the stock is %q", shop.holdOf(o.ID))
	}

	deliver(t, o.ID)
	if shop.paymentOf(o.ID).refunded {
		t.Error("its money went back")
	}
}

func deliver(t *testing.T, id string) {
	t.Helper()
	admin := newAdmin(t)
	for range 2 {
		got := testkit.Read[order](t, testkit.Call(t, http.MethodPost, app.URL+"/api/admin/orders/"+id+"/deliver", admin.token, "").Want(t, http.StatusOK))
		if got.Status != "Delivered" || got.DeliveredAt == nil {
			t.Errorf("got %+v", got)
		}
	}
	testkit.Eventually(t, "the Buyer is told that it is delivered", func() bool { return len(shop.told("order-delivered", id)) > 0 })
}

// 042 scenario 3, and the late money of scenario 5
func TestAnOrderThatNobodyPaysIsCancelledAndLateMoneyGoesBack(t *testing.T) {
	mug := newProduct(120_000, 1)
	b := newBuyer(t).wants(mug, 1)

	o := b.places(t, quick, 150_000)
	b.waitFor(t, o.ID, "Cancelled")

	testkit.Eventually(t, "the Buyer is told", func() bool { return len(shop.told("order-cancelled", o.ID)) > 0 })
	if shop.holdOf(o.ID) != "released" || !shop.paymentOf(o.ID).closed {
		t.Errorf("the stock is %q, and the payment %+v", shop.holdOf(o.ID), shop.paymentOf(o.ID))
	}
	if got := paid(t, news(o.ID, time.Now())); got != "SUCCESS" || !shop.paymentOf(o.ID).refunded {
		t.Errorf("the sidecar was told %q, and the payment is %+v", got, shop.paymentOf(o.ID))
	}
	if o = b.order(t, o.ID); o.Status != "Cancelled" {
		t.Errorf("the Order is %s", o.Status)
	}
}

func TestMoneyThatCameJustInTimeCountsBeforeItsNewsArrives(t *testing.T) {
	b := newBuyer(t).wants(newProduct(120_000, 1), 1)
	o := b.places(t, quick, 150_000)
	at := time.Now()
	testkit.Eventually(t, "Payment knows the Order", func() bool {
		return look(shop, func() bool {
			m := shop.payments[o.ID]
			if m != nil {
				m.paidAt = &at
			}
			return m != nil
		})
	})

	b.waitFor(t, o.ID, "Paid")

	testkit.Eventually(t, "the stock is taken", func() bool { return shop.holdOf(o.ID) == "consumed" })
}

// 042 FR-004
func TestTwoOrdersAtOnceGiveOne(t *testing.T) {
	mug := newProduct(120_000, 50)
	b := newBuyer(t).wants(mug, 1)
	var (
		placing sync.WaitGroup
		answers [5]testkit.Response
	)
	for i := range answers {
		placing.Go(func() { answers[i] = b.tryToPlace(t, app, 150_000) })
	}
	placing.Wait()

	var placed []string
	for _, a := range answers {
		switch p := testkit.Read[problem](t, a); a.StatusCode {
		case http.StatusCreated:
			placed = append(placed, testkit.Read[order](t, a).ID)
		case http.StatusConflict:
			// Whoever comes last finds the Cart empty.
			if p.Type != "order-open" && p.Type != "cart-empty" {
				t.Errorf("got %s", a.Content)
			}
		default:
			t.Errorf("got %d: %s", a.StatusCode, a.Content)
		}
	}
	if len(placed) != 1 {
		t.Fatalf("placed %v", placed)
	}
	testkit.Eventually(t, "only its stock is held", func() bool {
		return look(shop, func() bool { return shop.available(mug) == 49 })
	})

	p := testkit.Read[problem](t, b.wants(mug, 1).tryToPlace(t, app, 150_000).Want(t, http.StatusConflict))
	if p.Type != "order-open" || p.OrderID != placed[0] {
		t.Errorf("got %+v", p)
	}
}

// 042 FR-003 and scenario 2
func TestAnOrderThatCantBePlacedChangesNothing(t *testing.T) {
	mug, soldOut, huge := newProduct(120_000, 5), newProduct(95_000, 1), newProduct(9_007_199_254_740_000, 5)
	for name, c := range map[string]struct {
		buyer buyer
		total int64
		kind  string
		lines []string
	}{
		"another total":  {buyer: newBuyer(t).wants(mug, 1), total: 149_999, kind: "order-total-changed"},
		"an empty Cart":  {buyer: newBuyer(t), total: shipping, kind: "cart-empty"},
		"short of stock": {buyer: newBuyer(t).wants(mug, 1).wants(soldOut, 2), total: 340_000, kind: "cart-lines-not-buyable", lines: []string{soldOut + " NotEnoughAvailable 1"}},
		"too much money": {buyer: newBuyer(t).wants(huge, 2), total: 1, kind: "cart-lines-not-buyable", lines: []string{huge + " TotalTooLarge"}},
	} {
		t.Run(name, func(t *testing.T) {
			before := c.buyer.cart()
			p := testkit.Read[problem](t, c.buyer.tryToPlace(t, app, c.total).Want(t, http.StatusConflict))
			if p.Type != c.kind {
				t.Errorf("got %+v", p)
			}
			if !slices.Equal(p.named(), c.lines) {
				t.Errorf("it names %q", p.named())
			}
			if c.buyer.cart() != before {
				t.Error("the Cart changed")
			}
		})
	}
	if left := look(shop, func() int32 { return shop.available(mug) }); left != 5 {
		t.Errorf("%d mugs are left", left)
	}
}

func TestAProductThatBuyersCantSeeAnyMoreIsNamed(t *testing.T) {
	gone := uuid.NewString()
	p := testkit.Read[problem](t, newBuyer(t).wants(gone, 1).tryToPlace(t, app, 150_000).Want(t, http.StatusConflict))
	if !slices.Equal(p.named(), []string{gone + " Unavailable"}) {
		t.Errorf("got %+v", p)
	}
}

// 037 SR-009
func TestWhileAServiceIsAwayNothingIsPlacedAndNothingStaysHeld(t *testing.T) {
	for _, call := range []string{"GetCart", "GetProducts", "Reserve"} {
		t.Run(call, func(t *testing.T) {
			mug := newProduct(120_000, 5)
			b := newBuyer(t).wants(mug, 1)
			about := mug
			if call == "GetCart" {
				about = b.id
			}
			back := shop.failFor(call, about)
			p := testkit.Read[problem](t, b.tryToPlace(t, app, 150_000).Want(t, http.StatusServiceUnavailable))
			back()
			if p.Type != "order-unavailable" || b.cart() != 1 {
				t.Errorf("got %+v, and the Cart has %d lines", p, b.cart())
			}
			b.places(t, app, 150_000)
		})
	}
}

func TestAnOrderIsPlacedWhilePaymentIsAway(t *testing.T) {
	b := newBuyer(t).wants(newProduct(120_000, 5), 1)
	back := shop.failFor("OpenPayment", b.id)
	o := b.places(t, app, 150_000)
	back()
	testkit.Eventually(t, "Payment knows the Order", func() bool { return shop.paymentOf(o.ID).amount == o.Total })
}

// 042 FR-007
func TestBuyersSeeTheirOwnOrdersAndAdminsAll(t *testing.T) {
	mug := newProduct(120_000, 50)
	b, other, admin := newBuyer(t).wants(mug, 1), newBuyer(t).wants(mug, 1), newAdmin(t)
	own, others := b.places(t, app, 150_000), other.places(t, app, 150_000)
	type page struct {
		Items                      []order
		Page, PageSize, TotalCount int
	}
	list := func(who buyer, path string) page {
		return testkit.Read[page](t, testkit.Call(t, http.MethodGet, app.URL+path, who.token, "").Want(t, http.StatusOK))
	}
	has := func(p page, id string) bool {
		return slices.ContainsFunc(p.Items, func(o order) bool { return o.ID == id })
	}

	if got := list(b, "/api/orders"); got.TotalCount != 1 || got.Page != 1 || got.PageSize != 20 || !has(got, own.ID) {
		t.Errorf("the Buyer sees %+v", got)
	}
	if got := list(newBuyer(t), "/api/orders?page=2&pageSize=500"); got.TotalCount != 0 || got.Items == nil || got.PageSize != 100 {
		t.Errorf("a new Buyer sees %+v", got)
	}
	if got := list(admin, "/api/admin/orders?pageSize=100"); !has(got, own.ID) || !has(got, others.ID) || !slices.IsSortedFunc(got.Items, func(a, b order) int { return b.PlacedAt.Compare(a.PlacedAt) }) {
		t.Errorf("an Admin sees %d Orders", len(got.Items))
	}
	if got := list(admin, "/api/admin/orders?status=Delivered&pageSize=100"); has(got, own.ID) {
		t.Error("an Admin who asks for the Delivered ones sees another")
	}

	for name, c := range map[string]struct {
		method, path, token string
		status              int
	}{
		"another Buyer's Order":    {http.MethodGet, "/api/orders/" + others.ID, b.token, http.StatusNotFound},
		"no Order":                 {http.MethodGet, "/api/orders/" + uuid.NewString(), b.token, http.StatusNotFound},
		"no ID":                    {http.MethodGet, "/api/orders/nonsense", b.token, http.StatusNotFound},
		"nobody":                   {http.MethodGet, "/api/orders", "", http.StatusUnauthorized},
		"nobody at all Orders":     {http.MethodGet, "/api/admin/orders", "", http.StatusUnauthorized},
		"a Buyer at all Orders":    {http.MethodGet, "/api/admin/orders", b.token, http.StatusForbidden},
		"a Buyer who delivers":     {http.MethodPost, "/api/admin/orders/" + own.ID + "/deliver", b.token, http.StatusForbidden},
		"delivering an unpaid one": {http.MethodPost, "/api/admin/orders/" + own.ID + "/deliver", admin.token, http.StatusConflict},
		"delivering none":          {http.MethodPost, "/api/admin/orders/" + uuid.NewString() + "/deliver", admin.token, http.StatusNotFound},
		"an unknown status":        {http.MethodGet, "/api/admin/orders?status=Lost", admin.token, http.StatusBadRequest},
		"a page before the first":  {http.MethodGet, "/api/orders?page=0", b.token, http.StatusBadRequest},
		"a page that is no number": {http.MethodGet, "/api/orders?page=x", b.token, http.StatusBadRequest},
	} {
		t.Run(name, func(t *testing.T) { testkit.Call(t, c.method, app.URL+c.path, c.token, "").Want(t, c.status) })
	}
}

func TestEveryWrongFieldIsNamed(t *testing.T) {
	b := newBuyer(t)
	for body, fields := range map[string][]string{
		`{"expectedTotal":0}`: {"deliveryAddress", "expectedTotal"},
		`{"expectedTotal":1,"deliveryAddress":{"recipientName":" ","phone":"12","street":"\u0000","ward":"` + strings.Repeat("x", 101) + `","province":"Atlantis"}}`: {
			"deliveryAddress.phone", "deliveryAddress.province", "deliveryAddress.recipientName", "deliveryAddress.street", "deliveryAddress.ward"},
		`nonsense`: nil,
	} {
		p := testkit.Read[problem](t, testkit.Call(t, http.MethodPost, app.URL+"/api/orders", b.token, body).Want(t, http.StatusBadRequest))
		var got []string
		for field := range p.Errors {
			got = append(got, field)
		}
		if slices.Sort(got); !slices.Equal(got, fields) {
			t.Errorf("%s: got %v", body, got)
		}
	}
}

func TestOnlyTheSidecarBringsNewsAndNonsenseIsDropped(t *testing.T) {
	testkit.Call(t, http.MethodPost, app.URL+"/dapr/events/payment-succeeded", "", news(uuid.NewString(), time.Now())).Want(t, http.StatusUnauthorized)
	for _, body := range []string{`nonsense`, `{}`, `{"data":{"orderId":"` + uuid.NewString() + `"}}`} {
		if got := paid(t, body); got != "DROP" {
			t.Errorf("%s: the sidecar was told %q", body, got)
		}
	}
}

// Dapr delivers the event again after an error.
func TestNewsIsKeptWhileTheMoneyCantGoBack(t *testing.T) {
	unknown := uuid.NewString()
	back := shop.failFor("RefundPayment", unknown)
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodPost, app.URL+"/dapr/events/payment-succeeded", strings.NewReader(news(unknown, time.Now())))
	r.Header.Set("dapr-api-token", sidecarToken)
	testkit.Do(t, r).Want(t, http.StatusInternalServerError)
	back()
	if got := paid(t, news(unknown, time.Now())); got != "SUCCESS" {
		t.Errorf("the sidecar was told %q", got)
	}
}

// Temporal keeps what a workflow was told, so it must not learn where the Buyer lives.
func TestAWorkflowDoesntKnowTheBuyersAddress(t *testing.T) {
	o := newBuyer(t).wants(newProduct(120_000, 1), 1).places(t, app, 150_000)
	history := temporal.GetWorkflowHistory(t.Context(), "order-"+o.ID, "", false, enums.HISTORY_EVENT_FILTER_TYPE_ALL_EVENT)
	seen := 0
	for ; history.HasNext(); seen++ {
		event, err := history.Next()
		if err != nil {
			t.Fatal(err)
		}
		if text := event.String(); strings.Contains(text, "Bea") || strings.Contains(text, "0901") {
			t.Errorf("it knows: %s", text)
		}
	}
	if seen == 0 {
		t.Error("it has no history")
	}
}

func TestTheServiceIsUnwellWithoutItsDatabase(t *testing.T) {
	if got := app.Status("/alive"); got != http.StatusOK {
		t.Errorf("got %d", got)
	}
	t.Setenv("DATABASE_URL", "postgresql://nobody@127.0.0.1:1/none")
	without, err := startService(t.Context(), 0)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = without.Stop() }()
	testkit.Eventually(t, "it says that it is unwell", func() bool { return without.Status("/health") == http.StatusServiceUnavailable })
}
