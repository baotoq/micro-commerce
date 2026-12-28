// Package signin finds out who a request comes from, by its access token.
package signin

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"slices"
	"strings"
	"sync"
	"time"

	"github.com/coreos/go-oidc/v3/oidc"
	kerrors "github.com/go-kratos/kratos/v3/errors"
	"github.com/go-kratos/kratos/v3/middleware"
	"github.com/go-kratos/kratos/v3/transport"
	"github.com/google/uuid"
)

// adminRole is the realm's role for those who run the shop.
const adminRole = "admin"

// Identity is who a request comes from, by its validated access token.
type Identity struct {
	Account uuid.UUID
	Expires time.Time
	Admin   bool
}

type identityKey struct{}

func withIdentity(ctx context.Context, who Identity) context.Context {
	return context.WithValue(ctx, identityKey{}, who)
}

// Of says who the request comes from. It panics when Required didn't run, rather than serve someone without an Account.
func Of(ctx context.Context) Identity { return ctx.Value(identityKey{}).(Identity) }

// ErrUnauthenticated means that the token isn't one of ours, or no longer valid.
var ErrUnauthenticated = errors.New("unauthenticated")

// Authenticator validates an access token. It returns ErrUnauthenticated when the token is at fault, and another
// error when it can't tell.
type Authenticator interface {
	Authenticate(ctx context.Context, token string) (Identity, error)
}

var (
	errSignIn       = kerrors.Unauthorized("UNAUTHENTICATED", "Unauthorized")
	errNotAdmin     = kerrors.Forbidden("FORBIDDEN", "Forbidden")
	errSignInUnsure = kerrors.ServiceUnavailable("SIGN_IN_UNAVAILABLE", "Sign-in can't be checked right now.")
)

// Required lets only a valid access token through. Whose data is served follows from the token alone.
func Required(auth Authenticator) middleware.Middleware {
	return func(next middleware.Handler) middleware.Handler {
		return func(ctx context.Context, req any) (any, error) {
			tr, ok := transport.FromServerContext(ctx)
			if !ok {
				return nil, errSignIn
			}
			scheme, token, _ := strings.Cut(tr.RequestHeader().Get("Authorization"), " ")
			if !strings.EqualFold(scheme, "Bearer") || token == "" {
				return nil, errSignIn
			}
			who, err := auth.Authenticate(ctx, token)
			if errors.Is(err, ErrUnauthenticated) {
				return nil, errSignIn
			}
			if err != nil {
				return nil, errSignInUnsure.WithCause(err)
			}
			return next(withIdentity(ctx, who), req)
		}
	}
}

// AdminOnly goes after Required.
func AdminOnly(next middleware.Handler) middleware.Handler {
	return func(ctx context.Context, req any) (any, error) {
		if !Of(ctx).Admin {
			return nil, errNotAdmin
		}
		return next(ctx, req)
	}
}

// OIDC validates the identity provider's access tokens, as the C# services do.
type OIDC struct {
	authority string
	audience  string
	client    *http.Client

	mu       sync.Mutex
	verifier *oidc.IDTokenVerifier
}

func NewOIDC(authority, audience string) *OIDC {
	return &OIDC{authority: authority, audience: audience, client: &http.Client{Timeout: 10 * time.Second}}
}

func (o *OIDC) Authenticate(ctx context.Context, token string) (Identity, error) {
	verifier, err := o.discover(ctx)
	if err != nil {
		return Identity{}, err
	}
	// Despite its name it validates any signed JWT: signature, issuer, audience and expiry.
	verified, err := verifier.Verify(ctx, token)
	if err != nil {
		return Identity{}, ErrUnauthenticated
	}
	account, err := uuid.Parse(verified.Subject)
	if err != nil {
		return Identity{}, ErrUnauthenticated
	}
	var claims struct {
		Roles []string `json:"roles"`
	}
	if err := verified.Claims(&claims); err != nil {
		return Identity{}, ErrUnauthenticated
	}
	return Identity{Account: account, Expires: verified.Expiry, Admin: slices.Contains(claims.Roles, adminRole)}, nil
}

// discover reads the provider's configuration once. go-oidc's own discovery insists that the issuer is the address it
// asked, but in the cluster tokens carry the address that browsers use.
func (o *OIDC) discover(ctx context.Context) (*oidc.IDTokenVerifier, error) {
	o.mu.Lock()
	defer o.mu.Unlock()
	if o.verifier != nil {
		return o.verifier, nil
	}

	req, err := http.NewRequestWithContext(ctx, http.MethodGet, o.authority+"/.well-known/openid-configuration", nil)
	if err != nil {
		return nil, err
	}
	resp, err := o.client.Do(req)
	if err != nil {
		return nil, fmt.Errorf("identity provider: %w", err)
	}
	defer resp.Body.Close()
	var configuration struct {
		Issuer string `json:"issuer"`
		Keys   string `json:"jwks_uri"`
	}
	if err := json.NewDecoder(resp.Body).Decode(&configuration); err != nil || resp.StatusCode != http.StatusOK || configuration.Issuer == "" || configuration.Keys == "" {
		return nil, fmt.Errorf("identity provider: no usable configuration (status %d)", resp.StatusCode)
	}

	// The keys are fetched again long after this request, so its end must not stop that.
	keys := oidc.NewRemoteKeySet(oidc.ClientContext(context.WithoutCancel(ctx), o.client), configuration.Keys)
	o.verifier = oidc.NewVerifier(configuration.Issuer, keys, &oidc.Config{ClientID: o.audience})
	return o.verifier, nil
}
