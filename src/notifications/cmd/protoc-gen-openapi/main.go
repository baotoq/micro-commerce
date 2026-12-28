// Command protoc-gen-openapi writes openapi.yaml from the protobuf files. buf runs it (see buf.gen.yaml). It is gnostic's
// generator, plus what the protobuf files don't say: the sign-in, the problem details, and how the service writes JSON.
package main

import (
	"fmt"
	"strings"

	"github.com/google/gnostic/cmd/protoc-gen-openapi/generator"
	v3 "github.com/google/gnostic/openapiv3"
	"google.golang.org/protobuf/compiler/protogen"
	"google.golang.org/protobuf/reflect/protoreflect"
	"google.golang.org/protobuf/types/pluginpb"
)

const (
	bearer  = "bearer"
	problem = "ProblemDetails"
)

func main() {
	protogen.Options{}.Run(func(plugin *protogen.Plugin) error {
		plugin.SupportedFeatures = uint64(pluginpb.CodeGeneratorResponse_FEATURE_PROTO3_OPTIONAL)
		document, err := describe(plugin)
		if err != nil {
			return err
		}
		text, err := document.YAMLValue("Generated from the protobuf files by cmd/protoc-gen-openapi. DO NOT EDIT.")
		if err != nil {
			return err
		}
		_, err = plugin.NewGeneratedFile("openapi.yaml", "").Write(text)
		return err
	})
}

func describe(plugin *protogen.Plugin) (*v3.Document, error) {
	// The generator only writes to a file, which is read again and left out.
	draft := plugin.NewGeneratedFile("draft.yaml", "")
	draft.Skip()
	conf := generator.Configuration{
		Version: new("1.0.0"), Title: new("Notifications"), Description: new(""), Naming: new("json"), FQSchemaNaming: new(false),
		EnumType: new("string"), CircularDepth: new(2), DefaultResponse: new(false), OutputMode: new("merged"),
	}
	if err := generator.NewOpenAPIv3Generator(plugin, conf, plugin.Files).Run(draft); err != nil {
		return nil, err
	}
	text, err := draft.Content()
	if err != nil {
		return nil, err
	}
	document, err := v3.ParseDocument(text)
	if err != nil {
		return nil, err
	}

	addSignIn(document)
	for _, file := range plugin.Files {
		if file.Generate {
			if err := correctFile(document, file); err != nil {
				return nil, err
			}
		}
	}
	addProblem(document)
	return document, nil
}

func correctFile(d *v3.Document, file *protogen.File) error {
	for _, service := range file.Services {
		for _, method := range service.Methods {
			if err := correct(d, method); err != nil {
				return err
			}
		}
	}
	for _, message := range file.Messages {
		sayWhatIsThere(d, message)
	}
	return nil
}

// addSignIn says that every call needs an access token.
func addSignIn(d *v3.Document) {
	d.Security = []*v3.SecurityRequirement{{AdditionalProperties: []*v3.NamedStringArray{{Name: bearer, Value: &v3.StringArray{}}}}}
	d.Components.SecuritySchemes = &v3.SecuritySchemesOrReferences{AdditionalProperties: []*v3.NamedSecuritySchemeOrReference{{
		Name: bearer,
		Value: &v3.SecuritySchemeOrReference{Oneof: &v3.SecuritySchemeOrReference_SecurityScheme{
			SecurityScheme: &v3.SecurityScheme{Type: "http", Scheme: bearer, BearerFormat: "JWT"},
		}},
	}}}
}

// correct gives a call its refusals, and a stream its content type.
func correct(d *v3.Document, method *protogen.Method) error {
	id := method.Parent.GoName + "_" + method.GoName
	operation := find(d, id)
	if operation == nil {
		return fmt.Errorf("%s isn't in the document", id)
	}
	if method.Desc.IsStreamingServer() {
		for _, r := range operation.Responses.ResponseOrReference {
			for _, content := range r.Value.GetResponse().Content.AdditionalProperties {
				content.Name = "text/event-stream"
			}
		}
	}
	operation.Responses.Default = &v3.ResponseOrReference{Oneof: &v3.ResponseOrReference_Response{Response: &v3.Response{
		Description: "Refused, or something went wrong: 401 without a valid access token, 400 for an invalid request, 404 for what the Account doesn't have.",
		Content: &v3.MediaTypes{AdditionalProperties: []*v3.NamedMediaType{{
			Name:  "application/problem+json",
			Value: &v3.MediaType{Schema: reference(problem)},
		}}},
	}}}
	return nil
}

func find(d *v3.Document, id string) *v3.Operation {
	for _, path := range d.Paths.Path {
		for _, operation := range []*v3.Operation{path.Value.Get, path.Value.Post, path.Value.Put, path.Value.Delete, path.Value.Patch} {
			if operation != nil && operation.OperationId == id {
				return operation
			}
		}
	}
	return nil
}

// sayWhatIsThere marks what a response always has. The service also writes empty fields, and null for a message that isn't there.
func sayWhatIsThere(d *v3.Document, message *protogen.Message) {
	schema := schemaOf(d, message.GoIdent.GoName)
	if schema == nil || strings.HasSuffix(message.GoIdent.GoName, "Request") {
		return
	}
	for _, field := range message.Fields {
		isMessage := field.Desc.Kind() == protoreflect.MessageKind
		if !field.Desc.HasOptionalKeyword() || isMessage {
			schema.Required = append(schema.Required, field.Desc.JSONName())
		}
		if !field.Desc.HasOptionalKeyword() || !isMessage {
			continue
		}
		for _, property := range schema.Properties.AdditionalProperties {
			if s := property.Value.GetSchema(); s != nil && property.Name == field.Desc.JSONName() {
				s.Nullable = true
			}
		}
	}
}

func schemaOf(d *v3.Document, name string) *v3.Schema {
	for _, s := range d.Components.Schemas.AdditionalProperties {
		if s.Name == name {
			return s.Value.GetSchema()
		}
	}
	return nil
}

// addProblem describes what web.EncodeError sends.
func addProblem(d *v3.Document) {
	property := func(name, kind, description string) *v3.NamedSchemaOrReference {
		return &v3.NamedSchemaOrReference{Name: name, Value: &v3.SchemaOrReference{Oneof: &v3.SchemaOrReference_Schema{
			Schema: &v3.Schema{Type: kind, Description: description},
		}}}
	}
	schemas := d.Components.Schemas
	schemas.AdditionalProperties = append(schemas.AdditionalProperties, &v3.NamedSchemaOrReference{
		Name: problem,
		Value: &v3.SchemaOrReference{Oneof: &v3.SchemaOrReference_Schema{Schema: &v3.Schema{
			Type:        "object",
			Description: "What went wrong (RFC 9457).",
			Required:    []string{"status", "title"},
			Properties: &v3.Properties{AdditionalProperties: []*v3.NamedSchemaOrReference{
				property("status", "integer", ""),
				property("title", "string", "What to tell the reader."),
				property("type", "string", "Tells problems apart. It is left out when the status says enough."),
			}},
		}}},
	})
}

func reference(schema string) *v3.SchemaOrReference {
	return &v3.SchemaOrReference{Oneof: &v3.SchemaOrReference_Reference{
		Reference: &v3.Reference{XRef: "#/components/schemas/" + schema},
	}}
}
