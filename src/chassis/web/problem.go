package web

import (
	"encoding/json"
	"errors"
	"maps"
	nethttp "net/http"

	kerrors "github.com/go-kratos/kratos/v3/errors"
	"github.com/go-kratos/kratos/v3/middleware/recovery"
)

// Problem is an error that the caller is told about, as RFC 9457 problem details.
type Problem struct {
	Status int
	// Type is what the web app tells problems apart by. It may be empty.
	Type  string
	Title string
	// More goes next to the other fields.
	More map[string]any
}

func (p *Problem) Error() string { return p.Title }

// Unwrap lets Kratos log and count it with its status.
func (p *Problem) Unwrap() error { return kerrors.New(p.Status, p.Type, p.Title) }

// EncodeError answers with problem details, like the shop's other services. What went wrong inside stays in the log.
func EncodeError(w nethttp.ResponseWriter, _ *nethttp.Request, err error) {
	problem := &Problem{Status: nethttp.StatusInternalServerError, Title: "An error occurred while processing your request."}
	var known *kerrors.Error
	if !errors.As(err, &problem) && errors.As(err, &known) && known.Reason != recovery.ErrUnknownRequest.Reason {
		problem = &Problem{Status: int(known.Code), Title: known.Message}
	}
	if problem.Status == nethttp.StatusUnauthorized {
		w.Header().Set("WWW-Authenticate", "Bearer")
	}
	body := map[string]any{"status": problem.Status, "title": problem.Title}
	if problem.Type != "" {
		body["type"] = problem.Type
	}
	maps.Copy(body, problem.More)
	w.Header().Set("Content-Type", "application/problem+json")
	w.WriteHeader(problem.Status)
	_ = json.NewEncoder(w).Encode(body)
}
