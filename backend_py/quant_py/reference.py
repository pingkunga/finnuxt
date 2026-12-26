"""Library reference implementations (numpy/scipy) used only to cross-check quant_py.methods."""
from __future__ import annotations

import numpy as np
from scipy.optimize import minimize


def var_es_numpy(returns: np.ndarray, alpha: float = 0.95) -> tuple[float, float]:
    r = np.asarray(returns, dtype=float)
    q = np.quantile(r, round(1.0 - alpha, 12), method="lower")   # k-th worst value, no interpolation
    return float(-q), float(-r[r <= q].mean())


def erc_scipy_slsqp(cov: np.ndarray) -> np.ndarray:
    """Independent formulation: minimise the spread of risk contributions s.t. sum(w)=1, w>=0 (SLSQP)."""
    cov = cov / np.mean(np.diag(cov))   # ERC weights are scale-invariant; SLSQP is far more accurate on an O(1) matrix
    n = cov.shape[0]

    def spread(w):
        rc = w * (cov @ w)
        return float(np.sum((rc - rc.mean()) ** 2)) * 1e6

    res = minimize(spread, np.full(n, 1.0 / n), method="SLSQP", bounds=[(1e-9, 1.0)] * n,
                   constraints=[{"type": "eq", "fun": lambda w: w.sum() - 1.0}],
                   options={"ftol": 1e-16, "maxiter": 1000})
    return res.x / res.x.sum()
