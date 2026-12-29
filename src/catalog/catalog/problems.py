"""Refusals that a caller can act on, sent as problem details (RFC 9457). The web app tells them apart by type."""

import re
from typing import Any

from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse
from pydantic import BaseModel, ConfigDict
from starlette.exceptions import HTTPException

from catalog.domain import InvalidError


class Problem(Exception):  # noqa: N818
    def __init__(
        self, status: int, title: str, type_: str | None = None, errors: dict[str, list[str]] | None = None
    ) -> None:
        super().__init__(title)
        self.status = status
        self.title = title
        self.type = type_
        self.errors = errors


class ProblemDetails(BaseModel):
    """Describes a Problem's answer in openapi.yaml."""

    model_config = ConfigDict(use_attribute_docstrings=True)

    title: str
    status: int
    type: str = ""
    """Tells conflicts apart. It is left out when the status says enough."""
    errors: dict[str, list[str]] = {}
    """What is wrong with each field. It is left out unless the request is invalid."""


def refusals(described: dict[int, str]) -> dict[int | str, dict[str, Any]]:
    """What openapi.yaml says about an operation's failures.

    The default also keeps FastAPI from describing its own answer to an invalid request, which is never sent.
    """
    answers: dict[int | str, dict[str, Any]] = {"default": _answer("Something went wrong.")}
    for status, what in described.items():
        answers[status] = _answer(what)
    return answers


def _answer(what: str) -> dict[str, Any]:
    return {"model": ProblemDetails, "description": what}


def not_found() -> Problem:
    return Problem(404, "Not found.")


def conflict(type_: str, title: str) -> Problem:
    return Problem(409, title, type_)


def invalid(errors: dict[str, list[str]]) -> Problem:
    return Problem(400, "One or more validation errors occurred.", errors=errors)


def answer_problems(app: FastAPI) -> None:
    """Answers every failure with problem details, and tells nothing about those that nobody expected."""

    @app.exception_handler(Problem)
    async def problem(_: Request, error: Problem) -> JSONResponse:
        return _respond(error)

    @app.exception_handler(InvalidError)
    async def broken_rule(_: Request, error: InvalidError) -> JSONResponse:
        return _respond(invalid({field: [message] for field, message in error.errors.items()}))

    @app.exception_handler(RequestValidationError)
    async def bad_request(_: Request, error: RequestValidationError) -> JSONResponse:
        errors: dict[str, list[str]] = {}
        for item in error.errors():
            # ("body", "price"), or ("body", 17) for JSON that can't be read.
            field = next((part for part in item["loc"][1:] if isinstance(part, str)), "body")
            what = re.sub(r"^(Input|String|Value|URL) ", "", item["msg"]).lower()
            errors.setdefault(field, []).append(f"{field}: {what}.")
        return _respond(invalid(errors))

    @app.exception_handler(HTTPException)
    async def http_error(_: Request, error: HTTPException) -> JSONResponse:
        return _respond(Problem(error.status_code, str(error.detail)))

    # The error itself goes on to the server, which logs it.
    @app.exception_handler(Exception)
    async def unexpected(_: Request, __: Exception) -> JSONResponse:
        return _respond(Problem(500, "Something went wrong."))


def _respond(problem: Problem) -> JSONResponse:
    body = {"type": problem.type, "title": problem.title, "status": problem.status, "errors": problem.errors}
    return JSONResponse(
        {name: value for name, value in body.items() if value is not None},
        problem.status,
        media_type="application/problem+json",
    )
