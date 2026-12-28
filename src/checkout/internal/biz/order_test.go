package biz

import (
	"maps"
	"slices"
	"strings"
	"testing"

	"github.com/google/uuid"
)

func TestAnAddressNamesEachWrongPart(t *testing.T) {
	right := Address{Recipient: "Bea Buyer", Phone: "+84 (90) 123.45-67", Street: "12 Lê Lợi", Ward: "Bến Thành", Province: "Hồ Chí Minh"}
	for name, c := range map[string]struct {
		change func(*Address)
		wrong  []string
	}{
		"right":                {func(*Address) {}, nil},
		"the longest name":     {func(a *Address) { a.Recipient = strings.Repeat("ế", 100) }, nil},
		"a name too long":      {func(a *Address) { a.Recipient = strings.Repeat("ế", 101) }, []string{"recipientName"}},
		"only spaces":          {func(a *Address) { a.Street, a.Ward = "  ", "" }, []string{"street", "ward"}},
		"letters in the phone": {func(a *Address) { a.Phone = "0901234567x" }, []string{"phone"}},
		"a plus in the middle": {func(a *Address) { a.Phone = "0901+234567" }, []string{"phone"}},
		"too few digits":       {func(a *Address) { a.Phone = "090-123-4" }, []string{"phone"}},
		"too long a phone":     {func(a *Address) { a.Phone = strings.Repeat("1", 21) }, []string{"phone"}},
		"no known province":    {func(a *Address) { a.Province = "hồ chí minh" }, []string{"province"}},
	} {
		address := right
		c.change(&address)
		if got := slices.Sorted(maps.Keys(address.Trimmed().Wrong())); !slices.Equal(got, c.wrong) {
			t.Errorf("%s: got %v", name, got)
		}
	}
}

func TestThePriceGoesUpToTheLimitAndNoFurther(t *testing.T) {
	a, b := uuid.New(), uuid.New()
	products := map[uuid.UUID]Product{a: {Price: 40}, b: {Price: 10}}

	if _, total, problems := price([]CartLine{{a, 2}, {b, 2}}, products, 100); total != 100 || len(problems) != 0 {
		t.Errorf("got %d, %+v", total, problems)
	}
	if lines, total, problems := price([]CartLine{{a, 3}, {b, 2}}, products, 100); total != 20 || len(lines) != 1 || len(problems) != 1 || problems[0].ProductID != a {
		t.Errorf("got %+v, %d, %+v", lines, total, problems)
	}
	products[a] = Product{Price: MaxAmount}
	if _, _, problems := price([]CartLine{{a, 99}}, products, MaxAmount); len(problems) != 1 || problems[0].Reason != TotalTooLarge {
		t.Errorf("got %+v", problems)
	}
}
