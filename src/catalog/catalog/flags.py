"""Feature flags: switches that are turned while the service runs. src/flags/flags.json has them.

The code asks through OpenFeature, a standard that says nothing about who keeps the flags. Here that is flagd. It
sends its rules to this process, and again after each change. So asking takes no network call, and the last rules stay
while flagd is away.
"""

import logging

from openfeature import api
from openfeature.contrib.provider.flagd import FlagdProvider
from openfeature.contrib.provider.flagd.config import ResolverType
from openfeature.evaluation_context import EvaluationContext
from openfeature.event import EventDetails, ProviderEvent
from opentelemetry import trace

log = logging.getLogger(__name__)

SEARCH_BY_MEANING = "search-by-meaning"
NOBODY = "nobody"
"""Stands for all who don't say who they are. They count as one visitor."""


def _log_lost(event: EventDetails) -> None:
    log.warning("The feature flags stay as they are: %s", event.message)


class Flags:
    def __init__(self, address: str | None) -> None:
        """Without an address there are no flags, and everything is on."""
        if address:
            host, _, port = address.rpartition(":")
            api.add_handler(ProviderEvent.PROVIDER_ERROR, _log_lost)
            # Connects in the background, so the service also starts without flagd.
            api.set_provider(FlagdProvider(host=host, port=int(port), resolver_type=ResolverType.IN_PROCESS))
        self._client = api.get_client()

    def is_on(self, flag: str, visitor: str | None) -> bool:
        """The same visitor gets the same answer until the flag changes."""
        answer = self._client.get_boolean_details(
            flag, default_value=True, evaluation_context=EvaluationContext(targeting_key=visitor or NOBODY)
        )
        # The names are OpenTelemetry's. Who the visitor is stays out of the trace.
        trace.get_current_span().add_event(
            "feature_flag.evaluation",
            {
                "feature_flag.key": flag,
                "feature_flag.result.value": answer.value,
                "feature_flag.result.reason": str(answer.reason or "unknown").lower(),
            },
        )
        return answer.value

    def close(self) -> None:
        api.shutdown()
