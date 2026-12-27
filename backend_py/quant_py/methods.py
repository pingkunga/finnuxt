"""The hand-written methods: historical VaR/ES and equal-risk-contribution weights.
Acceptance tests: backend_py/tests/test_methods.py. Library cross-check: quant_py/reference.py (scipy/numpy).

Conventions shared with C#/MathNet/scipy (pin them identically on every side):
- inputs are simple daily returns; no annualisation inside these functions
- historical VaR/ES use the order-statistic definition below (no interpolation) so every language agrees
"""
from __future__ import annotations

import math

import numpy as np


def historical_var_es(returns: np.ndarray, alpha: float = 0.95) -> tuple[float, float]:
    """Historical Value-at-Risk and Expected Shortfall at confidence `alpha`, as POSITIVE loss fractions.

    Definition: sort returns ascending r_(1) <= ... <= r_(n); k = ceil(n * (1 - alpha));
        VaR = -r_(k)                      (the k-th worst return)
        ES  = -mean(r_(1), ..., r_(k))    (average of the k worst returns)
    Preconditions: 1-D, finite, n >= 1, 0 < alpha < 1. Raise ValueError otherwise.

    Floating-point note: 1 - 0.95 is 0.05000000000000004, so n * (1 - alpha) for n = 100 is 5.000000000000004 and a
    bare ceil would give 6. The product is therefore rounded to 9 decimals before ceil (same rule in C#).
    """
    r = np.asarray(returns, dtype=float)
    if r.ndim != 1 or r.size < 1 or not np.all(np.isfinite(r)):
        raise ValueError("returns must be a non-empty, finite, 1-D array")
    if not 0.0 < alpha < 1.0:
        raise ValueError("alpha must be in (0, 1)")
    k = max(1, int(math.ceil(round(r.size * (1.0 - alpha), 9))))
    worst = np.sort(r)[:k]
    return float(-worst[-1]), float(-worst.mean())


# Armijo test slack: near the optimum f changes by less than float resolution (~1e-16 * |f|), so a strict decrease test would
# reject good Newton steps and stall just above `tol`. Same constant in C# (RiskMath).
_F_SLACK = 1e-12


def erc_weights(cov: np.ndarray, tol: float = 1e-10, max_iter: int = 10_000) -> np.ndarray:
    """Equal-risk-contribution (risk parity), long-only, fully invested.

    Find w > 0, sum(w) = 1 such that w_i * (cov @ w)_i is the same for every i.

    Method: minimise  f(x) = 0.5 x'Σx - (1/n) Σ log x_i  over x > 0 with Newton's method + backtracking.
      grad f = Σx - 1/(n x)           =>  at the optimum  x_i (Σx)_i = 1/n  for every i  (equal contributions)
      hess f = Σ + diag(1 / (n x_i^2))  (positive definite, so f is strictly convex -> a unique minimiser)
    The minimiser x* has the ERC shape but not unit sum, so return x* / sum(x*) (scaling keeps the contributions equal).
    Preconditions: cov square, symmetric, positive definite. Raise ValueError otherwise.
    """
    sigma = np.asarray(cov, dtype=float)
    if sigma.ndim != 2 or sigma.shape[0] != sigma.shape[1] or sigma.shape[0] < 1 or not np.all(np.isfinite(sigma)):
        raise ValueError("cov must be a finite square matrix")
    if not np.allclose(sigma, sigma.T, rtol=1e-9, atol=1e-12):
        raise ValueError("cov must be symmetric")
    try:
        np.linalg.cholesky(sigma)
    except np.linalg.LinAlgError as e:
        raise ValueError("cov must be positive definite") from e

    n = sigma.shape[0]
    # ERC weights are invariant to a positive scaling of cov, but the absolute gradient tolerance is not (daily covariances are
    # ~1e-4): solve on cov / mean(diag) so `tol` means the same thing at any scale.
    sigma = sigma / np.mean(np.diag(sigma))

    def f(x):
        return 0.5 * x @ sigma @ x - np.log(x).sum() / n

    x = 1.0 / np.sqrt(np.diag(sigma))          # inverse-vol start (exact answer when cov is diagonal)
    x = x / np.sqrt(n)
    for _ in range(max_iter):
        g = sigma @ x - 1.0 / (n * x)
        if np.max(np.abs(g)) < tol:
            return x / x.sum()
        step = np.linalg.solve(sigma + np.diag(1.0 / (n * x * x)), -g)
        t, fx, slope = 1.0, f(x), g @ step
        while np.any(x + t * step <= 0.0) or f(x + t * step) > fx + 1e-4 * t * slope + _F_SLACK:
            t *= 0.5
            if t < 1e-16:
                raise RuntimeError("line search failed")
        x = x + t * step
    raise RuntimeError("ERC did not converge")
