"""Acceptance tests for quant_py.methods (hand-written) incl. cross-checks against numpy/scipy."""
import sys
import unittest
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from quant_py import methods  # noqa: E402


class HistoricalVarEs(unittest.TestCase):
    def test_known_answer_n100(self):
        r = -np.arange(1, 101) / 100.0           # -0.01 ... -1.00 ; k = ceil(100*0.05) = 5
        var, es = methods.historical_var_es(r, 0.95)
        self.assertAlmostEqual(var, 0.96, places=12)   # 5th worst = -0.96
        self.assertAlmostEqual(es, 0.98, places=12)    # mean(1.00, .99, .98, .97, .96)

    def test_single_worst_when_k_is_one(self):
        r = -np.arange(1, 21) / 100.0            # n=20 -> k=1
        var, es = methods.historical_var_es(r, 0.95)
        self.assertAlmostEqual(var, 0.20, places=12)
        self.assertAlmostEqual(es, 0.20, places=12)

    def test_order_independent_and_es_ge_var(self):
        rng = np.random.default_rng(1)
        r = rng.normal(0, 0.01, 500)
        a = methods.historical_var_es(r, 0.95)
        b = methods.historical_var_es(rng.permutation(r), 0.95)
        self.assertEqual(a, b)
        self.assertGreaterEqual(a[1], a[0])

    def test_rejects_bad_input(self):
        for bad in (np.array([]), np.array([0.1, np.nan]), np.ones((2, 2))):
            with self.assertRaises(ValueError):
                methods.historical_var_es(bad)
        with self.assertRaises(ValueError):
            methods.historical_var_es(np.array([0.1, 0.2]), alpha=1.0)


class ErcWeights(unittest.TestCase):
    def test_diagonal_cov_equals_inverse_vol(self):
        cov = np.diag([0.10 ** 2, 0.20 ** 2])
        np.testing.assert_allclose(methods.erc_weights(cov), [2 / 3, 1 / 3], atol=1e-7)

    def test_random_cov_equal_risk_contributions(self):
        rng = np.random.default_rng(2)
        a = rng.normal(size=(6, 6))
        cov = a @ a.T + 0.5 * np.eye(6)
        w = methods.erc_weights(cov)
        self.assertTrue(np.all(w > 0))
        self.assertAlmostEqual(w.sum(), 1.0, places=9)
        rc = w * (cov @ w)
        np.testing.assert_allclose(rc / rc.sum(), 1 / 6, atol=1e-6)

    def test_rejects_non_square_or_not_pd(self):
        with self.assertRaises(ValueError):
            methods.erc_weights(np.ones((2, 3)))
        with self.assertRaises(ValueError):
            methods.erc_weights(np.array([[1.0, 2.0], [2.0, 1.0]]))  # not positive definite


if __name__ == "__main__":
    unittest.main()


class CrossCheckAgainstLibraries(unittest.TestCase):
    """Hand-written vs numpy/scipy (tolerances: closed-form 1e-12, iterative 1e-5)."""

    def test_var_es_matches_numpy(self):
        from quant_py import reference
        rng = np.random.default_rng(3)
        for n in (60, 99, 100, 101, 725):
            r = rng.normal(0, 0.012, n)
            a, b = methods.historical_var_es(r, 0.95), reference.var_es_numpy(r, 0.95)
            np.testing.assert_allclose(a, b, atol=1e-12, err_msg=f"n={n}")

    def test_erc_matches_scipy_slsqp(self):
        from quant_py import reference
        rng = np.random.default_rng(4)
        a = rng.normal(size=(8, 8))
        cov = (a @ a.T + 2.0 * np.eye(8)) / 8000.0
        np.testing.assert_allclose(methods.erc_weights(cov), reference.erc_scipy_slsqp(cov), atol=1e-5)
