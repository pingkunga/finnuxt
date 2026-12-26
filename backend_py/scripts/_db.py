"""Read-only SQL through `docker exec` into a running Postgres container (no passwords in this repo:
psql inside the container uses the container's own POSTGRES_USER / POSTGRES_DB)."""
from __future__ import annotations

import csv
import io
import subprocess

DEFAULT_CONTAINER = "ptbackfill-db-1"


def query(sql: str, container: str = DEFAULT_CONTAINER) -> list[list[str]]:
    cmd = ["docker", "exec", container, "sh", "-c",
           'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -X -q -A -F "," --csv -c "$1"', "sh", sql]
    out = subprocess.run(cmd, check=True, capture_output=True, text=True, encoding="utf-8").stdout
    return list(csv.reader(io.StringIO(out)))
