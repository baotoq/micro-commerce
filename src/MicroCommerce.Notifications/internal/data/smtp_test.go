package data

import (
	"bufio"
	"fmt"
	"net"
	"strings"
	"testing"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
)

// refusing is an email service that takes no recipient. Mailpit takes everyone.
func refusing(t *testing.T, answer string) *SMTP {
	t.Helper()
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = listener.Close() })
	go func() {
		conn, err := listener.Accept()
		if err != nil {
			return
		}
		defer conn.Close()
		_, _ = fmt.Fprint(conn, "220 test\r\n")
		for lines := bufio.NewScanner(conn); lines.Scan(); {
			reply := "250 ok"
			if strings.HasPrefix(lines.Text(), "RCPT") {
				reply = answer
			}
			_, _ = fmt.Fprint(conn, reply+"\r\n")
		}
	}()
	mailer, err := NewSMTP(&conf.Data_SMTP{Host: "127.0.0.1", Port: int32(listener.Addr().(*net.TCPAddr).Port), From: "no-reply@micro-commerce.test"})
	if err != nil {
		t.Fatal(err)
	}
	return mailer
}

func TestARefusalNeverNamesTheAddress(t *testing.T) {
	mailer := refusing(t, "550 no such mailbox buyer@micro-commerce.test")

	err := mailer.Send(t.Context(), "buyer@micro-commerce.test", biz.Message{ID: "n1", Subject: "s", Text: "t", Link: "l"})

	if err == nil || !strings.Contains(err.Error(), "refused") || strings.Contains(err.Error(), "buyer@") {
		t.Errorf("got %v", err)
	}
}
