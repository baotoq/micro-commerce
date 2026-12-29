"""The description of the HTTP API, which is served as /openapi.json and committed as openapi.yaml."""

from typing import Any

from fastapi import FastAPI


def describe(app: FastAPI) -> None:
    """Corrects what FastAPI can't be told: refusals are sent as problem details, not as plain JSON."""
    generate = app.openapi

    def openapi() -> dict[str, Any]:
        document = generate()
        for path in document["paths"].values():
            for operation in path.values():
                operation["responses"] = dict(sorted(operation["responses"].items()))
                for status, response in operation["responses"].items():
                    content = response.get("content", {})
                    if not status.startswith("2") and "application/json" in content:
                        content["application/problem+json"] = content.pop("application/json")
        return document

    app.openapi = openapi  # type: ignore[method-assign]
