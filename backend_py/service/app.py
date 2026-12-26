"""Python (numpy/scipy) calculation sidecar for the risk page. Stdlib HTTP server: no web-framework dependency.
POST /compute {returns: [[...]], weights: [...], alpha} -> same fields as the C# EngineResult.  GET /healthz -> 200.
Only numbers are accepted; it has no database, secrets or user data. Listen on the internal network only."""
from __future__ import annotations

import json
import math
import os
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from quant_py import reference  # noqa: E402

MAX_BODY = 8 * 1024 * 1024
ANNUALIZATION = 252.0


def compute(payload: dict) -> dict:
    x = np.asarray(payload["returns"], dtype=float)
    w = np.asarray(payload["weights"], dtype=float)
    alpha = float(payload["alpha"])
    if x.ndim != 2 or x.shape[0] < 2 or x.shape[1] != w.size or w.size < 1:
        raise ValueError("bad shape")
    if not (np.all(np.isfinite(x)) and np.all(np.isfinite(w)) and 0.0 < alpha < 1.0 and math.isclose(w.sum(), 1.0, abs_tol=1e-9)):
        raise ValueError("bad values")
    cov = np.cov(x, rowvar=False, ddof=1)
    sw = cov @ w
    variance = float(w @ sw)
    rc = w * sw / variance
    var, es = reference.var_es_numpy(x @ w, alpha)
    return {
        "annVol": (np.sqrt(np.diag(cov) * ANNUALIZATION)).tolist(),
        "portfolioAnnVol": math.sqrt(variance * ANNUALIZATION),
        "riskContribution": rc.tolist(),
        "effectiveBets": float(1.0 / np.sum(rc * rc)),
        "var": var, "es": es,
        "ercWeights": reference.erc_scipy_slsqp(cov).tolist(),
    }


class Handler(BaseHTTPRequestHandler):
    def _send(self, code: int, body: dict | None = None) -> None:
        data = json.dumps(body).encode() if body is not None else b""
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self) -> None:  # noqa: N802
        self._send(200 if self.path == "/healthz" else 404, {"status": "ok"} if self.path == "/healthz" else None)

    def do_POST(self) -> None:  # noqa: N802
        if self.path != "/compute":
            return self._send(404)
        if self.headers.get("Content-Length") is None:
            self.close_connection = True
            return self._send(411, {"error": "Content-Length required"})
        length = int(self.headers["Content-Length"])
        if length <= 0 or length > MAX_BODY:
            self.close_connection = True
            return self._send(413 if length > MAX_BODY else 400)
        try:
            self._send(200, compute(json.loads(self.rfile.read(length))))
        except (ValueError, KeyError, TypeError, json.JSONDecodeError):
            self._send(400, {"error": "invalid request"})

    def log_message(self, fmt, *args) -> None:  # no request logging: payloads are numbers only, keep logs quiet
        pass


if __name__ == "__main__":
    port = int(os.environ.get("PORT", "8000"))
    ThreadingHTTPServer(("0.0.0.0", port), Handler).serve_forever()
