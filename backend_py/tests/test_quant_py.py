import sys
import unittest
from pathlib import Path

import numpy as np
import pandas as pd

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "scripts"))
from quant_py import loader, metrics  # noqa: E402
from clean_prices import drop_filled_days  # noqa: E402


def idx(n):
    return pd.date_range("2024-01-01", periods=n, freq="B")


class LoaderTests(unittest.TestCase):
    def test_lag_shifts_forward_and_rejects_negative(self):
        s = pd.Series([1.0, 2.0, 3.0], index=idx(3))
        out = loader.lag(s, 1)
        self.assertTrue(np.isnan(out.iloc[0]))
        self.assertEqual(out.iloc[1], 1.0)
        with self.assertRaises(ValueError):
            loader.lag(s, -1)

    def test_simple_returns_and_window_inclusive(self):
        p = pd.DataFrame({"A": [100.0, 110.0, 121.0, 133.1]}, index=idx(4))
        r = loader.simple_returns(p)
        self.assertEqual(len(r), 3)
        np.testing.assert_allclose(r["A"], 0.10)
        w = loader.window(p, str(p.index[1].date()), str(p.index[2].date()))
        self.assertEqual(len(w), 2)

    def test_select_universe_has_no_hard_coded_exclusion(self):
        p = pd.DataFrame({"A": [1.0], "SCB.BK": [1.0]})
        self.assertEqual(list(loader.select_universe(p).columns), ["A", "SCB.BK"])
        self.assertEqual(list(loader.select_universe(p, exclude=("SCB.BK",)).columns), ["A"])


class MetricsTests(unittest.TestCase):
    def test_risk_contribution_sums_to_one_and_equal_for_iid_equal_weights(self):
        rng = np.random.default_rng(0)
        r = pd.DataFrame(rng.normal(0, 0.01, (5000, 3)), columns=list("ABC"))
        w = pd.Series(1 / 3, index=r.columns)
        c = metrics.risk_contribution(r, w)
        self.assertAlmostEqual(c.sum(), 1.0, places=12)
        np.testing.assert_allclose(c, 1 / 3, atol=0.03)
        self.assertGreater(metrics.effective_bets(c), 2.9)

    def test_max_drawdown_known_path(self):
        r = pd.Series([0.1, -0.5, 0.2])  # wealth 1.1, 0.55, 0.66 -> dd = 0.55/1.1 - 1 = -0.5
        self.assertAlmostEqual(metrics.max_drawdown(r), -0.5, places=12)

    def test_ann_vol_uses_sample_std_and_252(self):
        r = pd.Series([0.01, -0.01, 0.01, -0.01])
        self.assertAlmostEqual(metrics.ann_vol(r), r.std(ddof=1) * np.sqrt(252))

    def test_calendar_year_returns_compounds(self):
        i = pd.to_datetime(["2023-12-28", "2023-12-29", "2024-01-02"])
        out = metrics.calendar_year_returns(pd.Series([0.1, 0.1, 0.05], index=i))
        self.assertAlmostEqual(out.loc[2023, "return"], 1.1 * 1.1 - 1)
        self.assertEqual(out.loc[2024, "days"], 1)

    def test_weights_must_sum_to_one(self):
        r = pd.DataFrame({"A": [0.01], "B": [0.02]})
        with self.assertRaises(ValueError):
            metrics.portfolio_returns(r, pd.Series({"A": 0.5, "B": 0.4}))


class CleanTests(unittest.TestCase):
    def test_drops_only_days_where_all_symbols_unchanged(self):
        d = idx(4)
        w = pd.DataFrame({"A": [10.0, 11.0, 11.0, 12.0], "B": [5.0, 5.5, 5.5, 5.0]}, index=d)
        clean, dropped = drop_filled_days(w)
        self.assertEqual(dropped, [d[2]])
        self.assertEqual(len(clean), 3)

    def test_keeps_day_when_one_symbol_moves(self):
        d = idx(3)
        w = pd.DataFrame({"A": [10.0, 10.0, 10.0], "B": [5.0, 5.5, 5.5]}, index=d)
        clean, dropped = drop_filled_days(w)
        self.assertEqual(dropped, [d[2]])  # day 2: A flat and B flat -> filled; day 1 kept (B moved)


if __name__ == "__main__":
    unittest.main()
