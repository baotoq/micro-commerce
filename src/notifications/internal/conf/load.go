// Package conf is the shape of configs/config.yaml.
package conf

import (
	"errors"
	"fmt"

	"github.com/go-kratos/kratos/v3/config"
	"google.golang.org/protobuf/reflect/protoreflect"
)

// Load reads the configuration once, and fails when anything is missing.
func Load(options ...config.Option) (*Bootstrap, error) {
	c := config.New(options...)
	defer c.Close()
	if err := c.Load(); err != nil {
		return nil, fmt.Errorf("read configuration: %w", err)
	}
	var b Bootstrap
	if err := c.Scan(&b); err != nil {
		return nil, fmt.Errorf("read configuration: %w", err)
	}
	if err := errors.Join(missing(b.ProtoReflect(), "")...); err != nil {
		return nil, err
	}
	return &b, nil
}

func missing(m protoreflect.Message, path string) (errs []error) {
	fields := m.Descriptor().Fields()
	for i := range fields.Len() {
		field := fields.Get(i)
		switch name := path + string(field.Name()); {
		case !m.Has(field):
			errs = append(errs, fmt.Errorf("the configuration has no %s", name))
		case field.Message() != nil && field.Message().ParentFile() == m.Descriptor().ParentFile():
			errs = append(errs, missing(m.Get(field).Message(), name+".")...)
		}
	}
	return errs
}
