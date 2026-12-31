"""Traces, metrics and logs go where the OTEL_* variables say, which Aspire sets. Without them, nothing is sent."""

import os
from collections.abc import Callable
from typing import Any

from fastapi import FastAPI
from opentelemetry import metrics, trace
from opentelemetry._logs import set_logger_provider
from opentelemetry.exporter.otlp.proto.http._log_exporter import OTLPLogExporter
from opentelemetry.exporter.otlp.proto.http.metric_exporter import OTLPMetricExporter
from opentelemetry.exporter.otlp.proto.http.trace_exporter import OTLPSpanExporter
from opentelemetry.instrumentation.fastapi import FastAPIInstrumentor
from opentelemetry.instrumentation.grpc import GrpcAioInstrumentorServer
from opentelemetry.instrumentation.httpx import HTTPXClientInstrumentor
from opentelemetry.instrumentation.logging import LoggingInstrumentor
from opentelemetry.instrumentation.sqlalchemy import SQLAlchemyInstrumentor
from opentelemetry.sdk._logs import LoggerProvider
from opentelemetry.sdk._logs.export import BatchLogRecordProcessor
from opentelemetry.sdk.metrics import MeterProvider
from opentelemetry.sdk.metrics.export import PeriodicExportingMetricReader
from opentelemetry.sdk.trace import ReadableSpan, TracerProvider
from opentelemetry.sdk.trace.export import BatchSpanProcessor
from opentelemetry.trace import Span


def trace_requests(app: FastAPI, tracing: TracerProvider) -> None:
    FastAPIInstrumentor.instrument_app(
        app,
        tracer_provider=tracing,
        excluded_urls="/health$",
        exclude_spans=["receive", "send"],
        server_request_hook=_remove_query,
    )


def _remove_query(span: Span, _: dict[str, Any]) -> None:
    """The query string holds what visitors search for, so it stays out of the trace. The route is still there."""
    if not isinstance(span, ReadableSpan) or span.attributes is None:
        return
    # The names of today, and those that OTEL_SEMCONV_STABILITY_OPT_IN changes them to. An attribute can't be removed.
    for name in ("http.url", "http.target", "url.full"):
        if isinstance(url := span.attributes.get(name), str):
            span.set_attribute(name, url.partition("?")[0])
    if "url.query" in span.attributes:
        span.set_attribute("url.query", "")


def start_telemetry(app: FastAPI) -> Callable[[], None]:
    """Returns how to send what is left. It must run before the database and gRPC are set up."""
    if not os.environ.get("OTEL_EXPORTER_OTLP_ENDPOINT"):
        return lambda: None

    # Their name comes from OTEL_SERVICE_NAME.
    tracing = TracerProvider()
    tracing.add_span_processor(BatchSpanProcessor(OTLPSpanExporter()))
    trace.set_tracer_provider(tracing)
    metering = MeterProvider([PeriodicExportingMetricReader(OTLPMetricExporter())])
    metrics.set_meter_provider(metering)
    logs = LoggerProvider()
    logs.add_log_record_processor(BatchLogRecordProcessor(OTLPLogExporter()))
    set_logger_provider(logs)

    trace_requests(app, tracing)
    SQLAlchemyInstrumentor().instrument()
    GrpcAioInstrumentorServer().instrument()  # type: ignore[no-untyped-call]
    HTTPXClientInstrumentor().instrument()
    LoggingInstrumentor().instrument()

    def stop() -> None:
        for provider in (tracing, metering, logs):
            provider.shutdown()

    return stop
