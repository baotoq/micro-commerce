//! Sends traces and logs to the collector that the `OTEL_*` variables name. Without one, only the console gets logs.

use http::HeaderMap;
use opentelemetry::global;
use opentelemetry::trace::TracerProvider;
use opentelemetry_appender_tracing::layer::OpenTelemetryTracingBridge;
use opentelemetry_http::HeaderExtractor;
use opentelemetry_otlp::{LogExporter, SpanExporter};
use opentelemetry_sdk::logs::SdkLoggerProvider;
use opentelemetry_sdk::propagation::TraceContextPropagator;
use opentelemetry_sdk::trace::SdkTracerProvider;
use tracing::Span;
use tracing_opentelemetry::OpenTelemetrySpanExt;
use tracing_subscriber::layer::SubscriberExt;
use tracing_subscriber::util::SubscriberInitExt;
use tracing_subscriber::{EnvFilter, Layer};

/// What has to be sent before the program ends.
#[derive(Default)]
pub struct Telemetry {
    traces: Option<SdkTracerProvider>,
    logs: Option<SdkLoggerProvider>,
}

/// Call it before the async runtime starts: the exporters bring a blocking HTTP client.
pub fn start() -> anyhow::Result<Telemetry> {
    let filter = || EnvFilter::try_from_default_env().unwrap_or_else(|_| EnvFilter::new("info"));
    let console = tracing_subscriber::fmt::layer().json().with_filter(filter());
    if std::env::var("OTEL_EXPORTER_OTLP_ENDPOINT").is_err() {
        tracing_subscriber::registry().with(console).try_init()?;
        return Ok(Telemetry::default());
    }

    // The providers read OTEL_SERVICE_NAME and OTEL_RESOURCE_ATTRIBUTES, which Aspire sets.
    let traces = SdkTracerProvider::builder().with_batch_exporter(SpanExporter::builder().with_http().build()?).build();
    let logs = SdkLoggerProvider::builder().with_batch_exporter(LogExporter::builder().with_http().build()?).build();
    global::set_text_map_propagator(TraceContextPropagator::new());
    tracing_subscriber::registry()
        .with(console)
        .with(tracing_opentelemetry::layer().with_tracer(traces.tracer("media")).with_filter(filter()))
        .with(OpenTelemetryTracingBridge::new(&logs).with_filter(filter()))
        .try_init()?;
    Ok(Telemetry { traces: Some(traces), logs: Some(logs) })
}

impl Telemetry {
    pub fn stop(&self) {
        let traces = self.traces.as_ref().map(SdkTracerProvider::shutdown);
        let logs = self.logs.as_ref().map(SdkLoggerProvider::shutdown);
        for error in [traces, logs].into_iter().flatten().filter_map(Result::err) {
            eprintln!("The last telemetry wasn't sent: {error}");
        }
    }
}

/// Makes the span part of the trace that the caller started.
pub fn continue_trace(span: &Span, headers: &HeaderMap) {
    let caller = global::get_text_map_propagator(|propagator| propagator.extract(&HeaderExtractor(headers)));
    // Fails only when no traces are sent.
    let _ = span.set_parent(caller);
}
