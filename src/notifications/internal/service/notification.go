// Package service turns requests into calls of the use cases, and their results into responses.
package service

import (
	"context"
	"time"

	"github.com/go-kratos/kratos/v3/errors"
	"github.com/google/uuid"
	"google.golang.org/protobuf/types/known/emptypb"
	"google.golang.org/protobuf/types/known/timestamppb"

	v1 "github.com/baotoq/micro-commerce/notifications/api/notifications/v1"
	"github.com/baotoq/micro-commerce/notifications/internal/biz"
)

const (
	defaultPageSize = 20
	maxPageSize     = 100
	keepAlive       = 20 * time.Second
	writeTimeout    = 10 * time.Second
)

// Identity is who a request comes from, by its validated access token.
type Identity struct {
	Account uuid.UUID
	Expires time.Time
}

type identityKey struct{}

// WithIdentity says who the request comes from. Only the sign-in middleware calls it.
func WithIdentity(ctx context.Context, who Identity) context.Context {
	return context.WithValue(ctx, identityKey{}, who)
}

// identity panics when no sign-in middleware ran, rather than serve someone without an Account.
func identity(ctx context.Context) Identity { return ctx.Value(identityKey{}).(Identity) }

type connectionKey struct{}

// WithConnection keeps hold of the connection's own context. Kratos hides from a stream that its browser has left.
func WithConnection(ctx context.Context) context.Context {
	return context.WithValue(ctx, connectionKey{}, ctx.Done())
}

func disconnected(ctx context.Context) <-chan struct{} {
	done, _ := ctx.Value(connectionKey{}).(<-chan struct{})
	return done
}

// NotificationService serves the signed-in Account its Notifications.
type NotificationService struct {
	v1.UnimplementedNotificationServiceServer

	uc  *biz.NotificationUsecase
	hub *biz.Hub
}

func NewNotificationService(uc *biz.NotificationUsecase, hub *biz.Hub) *NotificationService {
	return &NotificationService{uc: uc, hub: hub}
}

func (s *NotificationService) ListNotifications(ctx context.Context, req *v1.ListNotificationsRequest) (*v1.NotificationPage, error) {
	page, size := int32(1), int32(defaultPageSize)
	if req.Page != nil {
		page = *req.Page
	}
	if req.PageSize != nil {
		size = *req.PageSize
	}
	if page < 1 || size < 1 {
		return nil, errors.BadRequest("INVALID_PAGE", "page and pageSize must be 1 or more.")
	}
	size = min(size, maxPageSize)

	result, err := s.uc.List(ctx, identity(ctx).Account, int(page), int(size))
	if err != nil {
		return nil, err
	}
	reply := &v1.NotificationPage{Page: page, PageSize: size, TotalCount: int32(result.Total), UnreadCount: int32(result.Unread)}
	for _, n := range result.Items {
		item := &v1.Notification{Id: n.ID.String(), Kind: string(n.Kind), Title: n.Title, Text: n.Text, Link: n.Link, CreatedAt: timestamppb.New(n.CreatedAt)}
		if n.ReadAt != nil {
			item.ReadAt = timestamppb.New(*n.ReadAt)
		}
		reply.Items = append(reply.Items, item)
	}
	return reply, nil
}

func (s *NotificationService) WatchNotifications(_ *v1.WatchNotificationsRequest, stream v1.NotificationService_WatchNotificationsServer) error {
	who := identity(stream.Context())
	changes, unsubscribe := s.hub.Subscribe(who.Account)
	defer unsubscribe()
	expired := time.NewTimer(time.Until(who.Expires))
	defer expired.Stop()
	alive := time.NewTicker(keepAlive)
	defer alive.Stop()

	// At once, because something may have changed since the web app last read the list.
	changed := true
	for {
		// A browser that went away without a word must not hold this up.
		if s, ok := stream.(interface{ SetWriteDeadline(time.Time) error }); ok {
			_ = s.SetWriteDeadline(time.Now().Add(writeTimeout))
		}
		if err := stream.Send(&v1.NotificationsEvent{Changed: changed}); err != nil {
			return nil
		}
		select {
		case <-disconnected(stream.Context()):
			return nil
		case <-expired.C:
			return nil
		case <-s.hub.Closed():
			return nil
		case <-changes:
			changed = true
		case <-alive.C:
			changed = false
		}
	}
}

func (s *NotificationService) MarkAllRead(ctx context.Context, _ *v1.MarkAllReadRequest) (*emptypb.Empty, error) {
	return &emptypb.Empty{}, s.uc.MarkAllRead(ctx, identity(ctx).Account)
}

func (s *NotificationService) MarkRead(ctx context.Context, req *v1.MarkReadRequest) (*emptypb.Empty, error) {
	id, err := uuid.Parse(req.Id)
	if err != nil {
		return nil, biz.ErrNotFound
	}
	return &emptypb.Empty{}, s.uc.MarkRead(ctx, identity(ctx).Account, id)
}

func (s *NotificationService) ListEmailPreferences(ctx context.Context, _ *v1.ListEmailPreferencesRequest) (*v1.EmailPreferences, error) {
	preferences, err := s.uc.Preferences(ctx, identity(ctx).Account)
	if err != nil {
		return nil, err
	}
	reply := &v1.EmailPreferences{}
	for _, p := range preferences {
		reply.Preferences = append(reply.Preferences, &v1.EmailPreference{Kind: string(p.Kind), Label: p.Label, Email: p.On, Optional: p.Optional})
	}
	return reply, nil
}

func (s *NotificationService) SetEmailPreference(ctx context.Context, req *v1.SetEmailPreferenceRequest) (*emptypb.Empty, error) {
	if req.Email == nil {
		return nil, errors.BadRequest("INVALID_EMAIL", "email must be true or false.")
	}
	return &emptypb.Empty{}, s.uc.SetPreference(ctx, identity(ctx).Account, biz.Kind(req.Kind), *req.Email)
}
