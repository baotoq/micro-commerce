// Package biz holds the rules of an Order and of placing one. It knows nothing of HTTP, SQL or gRPC.
package biz

import (
	"errors"
	"slices"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/google/uuid"
)

// MaxAmount is the largest number that the web app reads exactly, in whole đồng.
const MaxAmount = 9_007_199_254_740_991

// Status goes from Awaiting Payment to Paid to Delivered, or from Awaiting Payment to Cancelled (042 FR-001).
type Status string

const (
	AwaitingPayment Status = "AwaitingPayment"
	Paid            Status = "Paid"
	Delivered       Status = "Delivered"
	Cancelled       Status = "Cancelled"
)

// IsStatus says whether an Order can have it.
func IsStatus(s Status) bool { return slices.Contains(s.Enum(), any(s)) }

// Enum lists all of them, for openapi.yaml too.
func (Status) Enum() []any { return []any{AwaitingPayment, Paid, Delivered, Cancelled} }

// Order is one purchase of a Cart. Its lines, Shipping Fee and Delivery Address are those of the moment it was placed
// (042 FR-002); only its status and the times that go with it change.
type Order struct {
	ID        uuid.UUID
	AccountID uuid.UUID
	Status    Status
	PlacedAt  time.Time
	// ExpiresAt is when the payment window closes.
	ExpiresAt   time.Time
	PaidAt      *time.Time
	DeliveredAt *time.Time
	Address     Address
	ItemsTotal  int64
	ShippingFee int64
	Total       int64
	Lines       []Line
}

// Line is one Product bought, with the name and price it had when the Order was placed.
type Line struct {
	ProductID uuid.UUID `json:"productId"`
	Name      string    `json:"productName"`
	UnitPrice int64     `json:"unitPrice"`
	Quantity  int32     `json:"quantity"`
}

// ErrNotFound means that there is no such Order, or that it isn't the Buyer's own.
var ErrNotFound = errors.New("no such Order")

// Address is where an Order is delivered. It is personal data and never logged.
type Address struct {
	Recipient, Phone, Street, Ward, Province string
}

const (
	maxPhoneLength = 20
	minPhoneDigits = 8
)

// The 34 provinces and centrally run cities since the 2025 reorganisation, which also dropped districts:
// https://en.baochinhphu.vn/names-and-administrative-centers-of-34-provinces-and-centrally-run-cities-specified-111250415094350491.htm
var provinces = []string{
	"An Giang", "Bắc Ninh", "Cà Mau", "Cao Bằng", "Cần Thơ", "Đà Nẵng", "Đắk Lắk", "Điện Biên",
	"Đồng Nai", "Đồng Tháp", "Gia Lai", "Hà Nội", "Hà Tĩnh", "Hải Phòng", "Hồ Chí Minh", "Huế",
	"Hưng Yên", "Khánh Hòa", "Lai Châu", "Lạng Sơn", "Lào Cai", "Lâm Đồng", "Nghệ An", "Ninh Bình",
	"Phú Thọ", "Quảng Ngãi", "Quảng Ninh", "Quảng Trị", "Sơn La", "Tây Ninh", "Thái Nguyên",
	"Thanh Hóa", "Tuyên Quang", "Vĩnh Long",
}

// Trimmed is the Address without spaces around its parts.
func (a Address) Trimmed() Address {
	return Address{
		Recipient: strings.TrimSpace(a.Recipient), Phone: strings.TrimSpace(a.Phone), Street: strings.TrimSpace(a.Street),
		Ward: strings.TrimSpace(a.Ward), Province: a.Province,
	}
}

// Wrong names each part that an Order can't have, with what is wrong. It expects a trimmed Address.
func (a Address) Wrong() map[string]string {
	wrong := map[string]string{}
	if !isText(a.Recipient, 100) {
		wrong["recipientName"] = "recipientName is required and at most 100 characters."
	}
	if !isText(a.Street, 200) {
		wrong["street"] = "street is required and at most 200 characters."
	}
	if !isText(a.Ward, 100) {
		wrong["ward"] = "ward is required and at most 100 characters."
	}
	if !isPhone(a.Phone) {
		wrong["phone"] = "phone must be a valid phone number."
	}
	if !slices.Contains(provinces, a.Province) {
		wrong["province"] = "province must be one of the 34 provinces."
	}
	return wrong
}

// isText also refuses the one character that PostgreSQL can't store.
func isText(s string, maxLength int) bool {
	return s != "" && utf8.RuneCountInString(s) <= maxLength && !strings.ContainsRune(s, 0)
}

// isPhone wants digits with an optional leading +, and spaces, dots, dashes or brackets between them.
func isPhone(s string) bool {
	digits := 0
	for i, c := range s {
		switch {
		case c >= '0' && c <= '9':
			digits++
		case c == '+' && i == 0, strings.ContainsRune(" .-()", c):
		default:
			return false
		}
	}
	return len(s) <= maxPhoneLength && digits >= minPhoneDigits
}
