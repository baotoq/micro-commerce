import json
import urllib.request
from threading import Lock

import jwt
from fastapi import Request

from catalog.problems import Problem

TIMEOUT = 10


class Auth:
    """Validates the identity provider's access tokens, as every service of the shop does itself.

    It waits for the provider while it reads its keys, so it runs in a worker thread (a plain def, not async).
    """

    def __init__(self, authority: str, audience: str) -> None:
        self._authority = authority
        self._audience = audience
        self._lock = Lock()
        self._provider: tuple[str, jwt.PyJWKClient] | None = None

    def require_admin(self, authorization: str | None) -> None:
        scheme, _, token = (authorization or "").partition(" ")
        if scheme.lower() != "bearer" or not token.strip():
            raise _sign_in()
        try:
            issuer, keys = self._discover()
            # The algorithm is fixed here and never taken from the token.
            claims = jwt.decode(
                token.strip(),
                keys.get_signing_key_from_jwt(token.strip()).key,
                algorithms=["RS256"],
                audience=self._audience,
                issuer=issuer,
                options={"require": ["exp", "sub"]},
            )
        except (jwt.PyJWKClientConnectionError, OSError) as error:
            raise Problem(
                503, "Sign-in can't be checked right now. Try again in a moment.", "sign-in-unavailable"
            ) from error
        except jwt.PyJWTError as error:
            raise _sign_in() from error
        roles = claims.get("roles")
        if not isinstance(roles, list) or "admin" not in roles:
            raise Problem(403, "Only an Admin can do this.")

    def _discover(self) -> tuple[str, jwt.PyJWKClient]:
        """Asks the provider for its configuration once, or again when that failed."""
        with self._lock:
            if self._provider is None:
                url = f"{self._authority}/.well-known/openid-configuration"
                with urllib.request.urlopen(url, timeout=TIMEOUT) as response:  # noqa: S310 - the address is configuration
                    provider = json.load(response)
                # The issuer is the address that browsers use, which in a cluster isn't the one that is asked here.
                self._provider = provider["issuer"], jwt.PyJWKClient(provider["jwks_uri"], timeout=TIMEOUT)
            return self._provider


def admin_only(request: Request) -> None:
    """A dependency of every operation that isn't public."""
    auth: Auth = request.app.state.auth
    auth.require_admin(request.headers.get("authorization"))


def _sign_in() -> Problem:
    return Problem(401, "Sign in first.")
