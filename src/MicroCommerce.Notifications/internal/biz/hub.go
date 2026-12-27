package biz

import (
	"sync"

	"github.com/google/uuid"
)

// Hub wakes the open streams of an Account when its Notifications change.
type Hub struct {
	mu      sync.Mutex
	streams map[uuid.UUID]map[chan struct{}]struct{}
	closing sync.Once
	closed  chan struct{}
}

func NewHub() *Hub {
	return &Hub{streams: map[uuid.UUID]map[chan struct{}]struct{}{}, closed: make(chan struct{})}
}

// Close ends every stream, so that the service can stop.
func (h *Hub) Close() { h.closing.Do(func() { close(h.closed) }) }

// Closed is closed once the service stops.
func (h *Hub) Closed() <-chan struct{} { return h.closed }

// Subscribe returns a channel that gets a value after each change, and a function that ends it. Changes that come
// faster than the stream sends them count as one.
func (h *Hub) Subscribe(account uuid.UUID) (<-chan struct{}, func()) {
	c := make(chan struct{}, 1)
	h.mu.Lock()
	defer h.mu.Unlock()
	if h.streams[account] == nil {
		h.streams[account] = map[chan struct{}]struct{}{}
	}
	h.streams[account][c] = struct{}{}
	return c, func() {
		h.mu.Lock()
		defer h.mu.Unlock()
		delete(h.streams[account], c)
		if len(h.streams[account]) == 0 {
			delete(h.streams, account)
		}
	}
}

// Changed wakes one Account's streams.
func (h *Hub) Changed(account uuid.UUID) {
	h.mu.Lock()
	defer h.mu.Unlock()
	wake(h.streams[account])
}

// ChangedAll wakes every stream, for when changes may have been missed.
func (h *Hub) ChangedAll() {
	h.mu.Lock()
	defer h.mu.Unlock()
	for _, streams := range h.streams {
		wake(streams)
	}
}

func wake(streams map[chan struct{}]struct{}) {
	for c := range streams {
		select {
		case c <- struct{}{}:
		default: // It is still to send an earlier change.
		}
	}
}
