// Package config reads a service's configs/config.yaml.
package config

import (
	"errors"
	"fmt"

	"github.com/go-kratos/kratos/v3/config"
	"github.com/go-kratos/kratos/v3/config/env"
	"github.com/go-kratos/kratos/v3/config/file"
	"google.golang.org/protobuf/proto"
	"google.golang.org/protobuf/reflect/protoreflect"
)

// Load reads the file or folder into a message once, and fails when anything is missing. ${NAME} in it comes from the
// environment.
func Load(path string, into proto.Message) error {
	c := config.New(config.WithSource(env.NewSource(), file.NewSource(path)))
	defer c.Close()
	if err := c.Load(); err != nil {
		return fmt.Errorf("read configuration: %w", err)
	}
	if err := c.Scan(into); err != nil {
		return fmt.Errorf("read configuration: %w", err)
	}
	return errors.Join(missing(into.ProtoReflect(), "")...)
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
