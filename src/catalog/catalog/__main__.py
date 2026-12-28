import logging
import os

import uvicorn

from catalog.config import read_config
from catalog.service import create_service
from catalog.telemetry import start_telemetry

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")
config = read_config(os.environ)
app = create_service(config)
stop_telemetry = start_telemetry(app)
try:
    uvicorn.run(app, host="0.0.0.0", port=config.port, log_config=None, access_log=False, server_header=False)  # noqa: S104
finally:
    stop_telemetry()
