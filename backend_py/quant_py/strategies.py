"""Weight rules for the walk-forward study. Each takes a (T x n) block of simple daily returns known at the decision date
(no future rows) and returns long-only weights that sum to 1 with every weight <= max_weight.

Every algorithm is deliberately simple and fixed-iteration so the C# port reproduces it exactly (parity tests):
- cap_weights: water-filling (clip, redistribute the excess pro rata among the uncapped names, repeat)
- min_variance: FISTA projected gradient on cov / mean(diag), fixed step 1 / trace, fixed iteration count, projection onto
  {w >= 0, sum w = 1, w <= cap} by bisection
"""
from __future__ import annotations

import numpy as np

from .methods import erc_weights

NAMES = ("equal", "inverse_vol", "erc", "min_variance", "momentum_tilt")


def cap_weights(w: np.ndarray, cap: float) -> np.ndarray:
    """Cap each weight at `cap`, handing the excess to the uncapped names in proportion to their weight. Sums to 1."""
    w = np.asarray(w, dtype=float)
    n = w.size
    if cap * n < 1.0 - 1e-12:
        raise ValueError("max_weight too small for the number of names")
    w = w / w.sum()
    for _ in range(n + 1):
        over = w > cap + 1e-15
        if not over.any():
            return w
        excess = float((w[over] - cap).sum())
        w = np.where(over, cap, w)
        free = ~over & (w < cap - 1e-15)
        if not free.any():
            return w / w.sum()
        w[free] += excess * w[free] / w[free].sum()
    return w / w.sum()


def _project_capped_simplex(v: np.ndarray, cap: float) -> np.ndarray:
    """Euclidean projection of v onto {w: 0 <= w <= cap, sum w = 1} (bisection on the shift, 60 steps)."""
    lo, hi = float(v.min() - cap), float(v.max())
    for _ in range(60):
        mid = 0.5 * (lo + hi)
        if np.clip(v - mid, 0.0, cap).sum() > 1.0:
            lo = mid
        else:
            hi = mid
    return np.clip(v - 0.5 * (lo + hi), 0.0, cap)


def equal(rets: np.ndarray, cap: float, **_) -> np.ndarray:
    n = rets.shape[1]
    return cap_weights(np.full(n, 1.0 / n), cap)


def inverse_vol(rets: np.ndarray, cap: float, **_) -> np.ndarray:
    vol = rets.std(axis=0, ddof=1)
    return cap_weights(1.0 / vol, cap)


def erc(rets: np.ndarray, cap: float, **_) -> np.ndarray:
    return cap_weights(erc_weights(np.cov(rets, rowvar=False, ddof=1)), cap)


def min_variance(rets: np.ndarray, cap: float, fista_iterations: int = 5000, **_) -> np.ndarray:
    sigma = np.cov(rets, rowvar=False, ddof=1)
    sigma = sigma / np.mean(np.diag(sigma))
    n = sigma.shape[0]
    step = 1.0 / np.trace(sigma)          # trace >= largest eigenvalue, so 1/trace is a safe gradient step
    x = np.full(n, 1.0 / n)
    y, t = x.copy(), 1.0
    for _ in range(fista_iterations):
        x_new = _project_capped_simplex(y - step * (2.0 * sigma @ y), cap)
        t_new = 0.5 * (1.0 + np.sqrt(1.0 + 4.0 * t * t))
        y = x_new + ((t - 1.0) / t_new) * (x_new - x)
        x, t = x_new, t_new
    return x


def momentum_tilt(rets: np.ndarray, cap: float, skip_days: int = 21, tilt_strength: float = 0.5, **_) -> np.ndarray:
    """ERC weights multiplied by 1 + s * (2 * rank_pct - 1), where rank_pct in [0,1] ranks the 12-1 month return
    (compounded over the window EXCLUDING the last `skip_days` returns). Then capped."""
    base = erc_weights(np.cov(rets, rowvar=False, ddof=1))
    mom = np.prod(1.0 + rets[: rets.shape[0] - skip_days], axis=0) - 1.0
    order = np.argsort(np.argsort(mom, kind="stable"), kind="stable")
    rank_pct = order / max(rets.shape[1] - 1, 1)
    return cap_weights(base * (1.0 + tilt_strength * (2.0 * rank_pct - 1.0)), cap)


STRATEGIES = {"equal": equal, "inverse_vol": inverse_vol, "erc": erc, "min_variance": min_variance, "momentum_tilt": momentum_tilt}
