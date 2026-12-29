"""Writes openapi.yaml from the code. generate.sh runs it."""

from pathlib import Path

import yaml

from catalog.config import Config
from catalog.service import create_service

# Nothing starts, so the settings don't matter.
service = create_service(
    Config(host="", port=0, grpc_port=0, database_url="", grpc_token="", oidc_authority="", oidc_audience="")
)
text = yaml.safe_dump(service.openapi(), sort_keys=False, allow_unicode=True, width=120)
Path(__file__).with_name("openapi.yaml").write_text(text, encoding="utf-8")
