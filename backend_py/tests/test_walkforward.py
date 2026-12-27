import unittest

import numpy as np
import pandas as pd

from quant_py.loader import build_universe
from quant_py.strategies import cap_weights, erc, equal, inverse_vol, min_variance, momentum_tilt
from quant_py.walkforward import KillRule, run_walkforward


def synth_prices(n_days=700, n_assets=8, seed=1, start="2020-01-01"):
    rng = np.random.default_rng(seed)
    idx = pd.bdate_range(start, periods=n_days)
    vols = np.linspace(0.008, 0.02, n_assets)
    rets = rng.normal(0.0004, vols, size=(n_days, n_assets))
    return pd.DataFrame(100 * np.cumprod(1 + rets, axis=0), index=idx, columns=[f"S{i}.BK" for i in range(n_assets)])


class UniverseTests(unittest.TestCase):
    def setUp(self):
        self.p = synth_prices(400, 4)
        self.p.loc[self.p.index[:150], "S3.BK"] = np.nan          # a symbol that starts late (any ticker, same rule)
        self.start, self.end = str(self.p.index[0].date()), str(self.p.index[-1].date())

    def test_rule_excludes_late_symbol_with_message_naming_dates(self):
        keep, rep = build_universe(self.p, self.start, self.end)
        self.assertNotIn("S3.BK", keep)
        self.assertIn("starts", rep.loc["S3.BK", "reason"])
        self.assertIn(self.p.index[150].date().isoformat(), rep.loc["S3.BK", "reason"])
        self.assertEqual(keep, ["S0.BK", "S1.BK", "S2.BK"])

    def test_user_overrides_win_and_are_recorded(self):
        keep, rep = build_universe(self.p, self.start, self.end, force_include=["S3.BK"], force_exclude=["S0.BK"])
        self.assertEqual(keep, ["S1.BK", "S2.BK", "S3.BK"])
        self.assertIn("user choice", rep.loc["S3.BK", "decision"])
        self.assertIn("user choice", rep.loc["S0.BK", "decision"])

    def test_enter_when_available_keeps_symbol(self):
        keep, rep = build_universe(self.p, self.start, self.end, incomplete_history="enter_when_available")
        self.assertIn("S3.BK", keep)
        self.assertIn("enters when history allows", rep.loc["S3.BK", "decision"])


class StrategyTests(unittest.TestCase):
    def setUp(self):
        self.rets = synth_prices(300, 6).pct_change().dropna().to_numpy()

    def test_all_strategies_long_only_sum_one_and_capped(self):
        for fn in (equal, inverse_vol, erc, min_variance, momentum_tilt):
            w = fn(self.rets, 0.30)
            self.assertAlmostEqual(w.sum(), 1.0, places=9, msg=fn.__name__)
            self.assertTrue((w >= -1e-12).all() and (w <= 0.30 + 1e-9).all(), fn.__name__)

    def test_cap_weights_redistributes_excess(self):
        w = cap_weights(np.array([0.7, 0.2, 0.1]), 0.5)
        self.assertAlmostEqual(w.sum(), 1.0)
        self.assertAlmostEqual(w[0], 0.5)
        self.assertAlmostEqual(w[1] / w[2], 2.0, places=6)

    def test_min_variance_matches_closed_form_when_unconstrained(self):
        rng = np.random.default_rng(3)
        x = rng.normal(0, [0.01, 0.02, 0.04], size=(5000, 3))
        cov = np.cov(x, rowvar=False, ddof=1)
        closed = np.linalg.solve(cov, np.ones(3)); closed /= closed.sum()    # all positive here, so no constraint binds
        self.assertTrue((closed > 0).all())
        np.testing.assert_allclose(min_variance(x, 1.0), closed, atol=1e-4)


class WalkForwardTests(unittest.TestCase):
    def test_no_lookahead_weights_ignore_future_prices(self):
        p = synth_prices()
        cut = p.index[450]
        corrupted = p.copy()
        corrupted.loc[corrupted.index > cut] *= np.random.default_rng(9).uniform(0.3, 3, size=corrupted.loc[corrupted.index > cut].shape)
        a = run_walkforward(p, "erc", lookback=120)
        b = run_walkforward(corrupted, "erc", lookback=120)
        wa, wb = a.weights.loc[a.weights.index <= cut], b.weights.loc[b.weights.index <= cut]
        self.assertGreater(len(wa), 3)
        pd.testing.assert_frame_equal(wa, wb)
        # NAV up to the cut is also unchanged
        pd.testing.assert_series_equal(a.nav.loc[:cut], b.nav.loc[:cut])

    def test_leaky_strategy_looks_too_good(self):
        from quant_py import strategies as st
        p = synth_prices(600, 6, seed=4)
        rets = p.pct_change().to_numpy()
        row_of = {rets[i].tobytes(): i for i in range(1, len(rets))}

        def leaky(block, cap, **_):
            i = row_of[block[-1].tobytes()]          # which day is this decision being made on
            w = np.full(block.shape[1], 1.0 / block.shape[1])
            if i + 1 < len(rets):                    # peek at tomorrow: impossible without look-ahead
                w = np.zeros(block.shape[1]); w[int(np.argmax(rets[i + 1]))] = 1.0
            return w
        st.STRATEGIES["leaky"] = leaky
        try:
            honest = run_walkforward(p, "equal", lookback=60, bps_per_side=0, max_weight=1.0, rebalance="daily")
            cheat = run_walkforward(p, "leaky", lookback=60, bps_per_side=0, max_weight=1.0, rebalance="daily")
        finally:
            st.STRATEGIES.pop("leaky", None)
        self.assertGreater(cheat.nav.iloc[-1], 10 * honest.nav.iloc[-1])

    def test_reduction_daily_rebalance_zero_cost_equals_equal_weight(self):
        p = synth_prices(300, 5, seed=2)
        res = run_walkforward(p, "equal", lookback=2, rebalance="daily", bps_per_side=0, max_weight=1.0, min_names=5)
        r = p.pct_change().dropna()
        expected = r.mean(axis=1).loc[res.nav.index[1:]]
        np.testing.assert_allclose(res.daily_return.iloc[1:].to_numpy(), expected.to_numpy(), atol=1e-12)

    def test_costs_reduce_nav_and_turnover_is_recorded(self):
        p = synth_prices()
        free = run_walkforward(p, "inverse_vol", lookback=120, bps_per_side=0)
        paid = run_walkforward(p, "inverse_vol", lookback=120, bps_per_side=50)
        self.assertLess(paid.nav.iloc[-1], free.nav.iloc[-1])
        self.assertGreater(paid.turnover.sum(), 0)
        self.assertAlmostEqual(paid.turnover.iloc[0], 1.0)   # first trade: 100% of NAV from cash

    def test_late_listing_enters_only_after_enough_history(self):
        p = synth_prices(600, 6, seed=5)
        p.loc[p.index[:300], "S5.BK"] = np.nan
        res = run_walkforward(p, "equal", lookback=100, max_weight=1.0)
        first_with = res.weights.index[(res.weights["S5.BK"] > 0)][0]
        self.assertGreaterEqual(p.index.get_loc(first_with), 300 + 100)

    def test_kill_rule_goes_to_cash_after_drawdown(self):
        p = synth_prices(500, 6, seed=6)
        crash_at = 330
        p.iloc[crash_at:] = p.iloc[crash_at:] * 0.5     # one-day -50% on every name
        killed = run_walkforward(p, "equal", lookback=100, kill=KillRule(max_drawdown=0.30, cooldown_days=21, calendar_year_cap=None))
        self.assertTrue(any("drawdown" in e for e in killed.events))
        self.assertTrue(killed.in_cash.any())
        # while in cash the NAV is flat
        flat = killed.nav[killed.in_cash & killed.in_cash.shift(1, fill_value=False)]
        self.assertLess(flat.pct_change().abs().max(), 1e-12)

    def test_refuses_prices_past_allowed_end(self):
        p = synth_prices(100, 5)
        with self.assertRaises(ValueError):
            run_walkforward(p, "equal", lookback=20, end=str(p.index[50].date()))


if __name__ == "__main__":
    unittest.main()


class BaselineTests(unittest.TestCase):
    def _px(self):
        idx = pd.bdate_range("2022-01-03", periods=120)
        a = pd.Series(100.0 * np.cumprod(1 + np.where(np.arange(120) % 2 == 0, 0.01, -0.005)), index=idx)
        return pd.DataFrame({"A": a, "B": 50.0 * 1.0002 ** np.arange(120)}, index=idx)

    def test_single_asset_hold_pays_only_the_entry_cost(self):
        from quant_py.baselines import run_fixed_mix
        px = self._px()
        r0 = run_fixed_mix(px, {"A": 1.0}, start=px.index[1], bps_per_side=0.0)
        r1 = run_fixed_mix(px, {"A": 1.0}, start=px.index[1], bps_per_side=20.0)
        self.assertAlmostEqual(r0.nav.iloc[-1], px["A"].iloc[-1] / px["A"].iloc[1], places=10)
        self.assertAlmostEqual(r1.nav.iloc[-1] / r0.nav.iloc[-1], 1 - 0.002, places=10)
        self.assertAlmostEqual(r1.turnover.iloc[0], 1.0)
        self.assertAlmostEqual(r1.turnover.iloc[1:].sum(), 0.0)

    def test_cash_leg_compounds_at_the_stated_rate(self):
        from quant_py.baselines import run_fixed_mix, with_cash
        px = with_cash(self._px(), 0.02)
        r = run_fixed_mix(px[["CASH"]], {"CASH": 1.0}, start=px.index[1], bps_per_side=0.0)
        self.assertAlmostEqual(r.nav.iloc[-1], 1.02 ** (118 / 252), places=9)

    def test_mix_rebalances_back_to_target_and_charges_turnover(self):
        from quant_py.baselines import run_fixed_mix
        px = self._px()
        r = run_fixed_mix(px, {"A": 0.6, "B": 0.4}, start=px.index[1], bps_per_side=20.0)
        self.assertGreater(r.turnover.iloc[1:].sum(), 0.0)          # month-end rebalances trade the drift
        self.assertTrue((r.cost >= 0).all())


class LagAndStateTests(unittest.TestCase):
    def test_lag_delays_first_entry_and_every_trade_by_one_day(self):
        p = synth_prices(500, 6, seed=11)
        a = run_walkforward(p, "equal", lookback=100, lag=0)
        b = run_walkforward(p, "equal", lookback=100, lag=1)
        pos = list(p.index[1:])
        self.assertEqual(pos.index(b.weights.index[0]), pos.index(a.weights.index[0]) + 1)
        self.assertIn(len(b.weights), (len(a.weights), len(a.weights) - 1))   # a decision on the very last day never executes
        for ta, tb in zip(a.weights.index[1:], b.weights.index[1:]):
            self.assertEqual(pos.index(tb), pos.index(ta) + 1)

    def test_queued_rebalance_cannot_override_a_kill_exit(self):
        p = synth_prices(500, 6, seed=6)
        p.iloc[330:] = p.iloc[330:] * 0.5
        k = KillRule(max_drawdown=0.30, cooldown_days=21, calendar_year_cap=None)
        for lag in (0, 1, 2):
            res = run_walkforward(p, "equal", lookback=100, kill=k, lag=lag)
            self.assertTrue(res.in_cash.any(), lag)
            # whenever the exit is flagged as executed the held book really is flat
            self.assertTrue((res.held[res.in_cash].sum(axis=1) < 1e-9).all(), lag)

    def test_calendar_year_cap_works_without_a_drawdown_rule(self):
        p = synth_prices(800, 6, seed=12)
        p.iloc[600:] = p.iloc[600:] * 0.6
        res = run_walkforward(p, "equal", lookback=100, kill=KillRule(max_drawdown=None, calendar_year_cap=0.25))
        self.assertTrue(any("calendar-year" in e for e in res.events))

    def test_cash_earns_the_stated_rate(self):
        p = synth_prices(500, 6, seed=6)
        p.iloc[330:] = p.iloc[330:] * 0.5
        k = KillRule(max_drawdown=0.30, cooldown_days=400, calendar_year_cap=None)
        res = run_walkforward(p, "equal", lookback=100, kill=k, cash_annual=0.05)
        flat = res.daily_return[res.in_cash & res.in_cash.shift(1, fill_value=False)]
        self.assertGreater(len(flat), 5)
        self.assertTrue(np.allclose(flat, 1.05 ** (1 / 252) - 1, atol=1e-12))

    def test_live_from_forces_a_first_decision_and_starts_fresh_state(self):
        p = synth_prices(600, 6, seed=13)
        lf = p.index[400]
        res = run_walkforward(p, "equal", lookback=100, lag=1, live_from=str(lf.date()))
        self.assertEqual(res.nav.iloc[0] < 1.0 + 1e-12, True)       # fresh NAV, only the entry cost applied
        self.assertEqual(res.nav.index[0], p.index[p.index.get_loc(lf) + 1])  # decided at live_from, executed one day later
        # prices before live_from still fed the lookback: the first weights are not equal-from-nothing
        self.assertTrue(np.isfinite(res.held.to_numpy()).all())

    def test_held_weights_sum_to_one_when_invested(self):
        p = synth_prices(500, 6, seed=14)
        res = run_walkforward(p, "erc", lookback=100, lag=1)
        self.assertTrue(np.allclose(res.held.sum(axis=1), 1.0, atol=1e-9))


class ResearchStatsTests(unittest.TestCase):
    def test_cap_breach_counts_and_partial_years(self):
        from quant_py.stats import count_cap_breaches
        idx = pd.bdate_range("2022-12-01", "2024-03-29")
        r = pd.Series(0.0, index=idx)
        r.loc["2023-06-01"] = -0.30                       # one -30% day in 2023
        out = count_cap_breaches(r, 0.25)
        self.assertEqual(out["breach_years"], [2023])
        self.assertIn(2022, out["partial_years"]); self.assertIn(2024, out["partial_years"])

    def test_risk_contribution_sums_to_one_and_equal_vol_uncorrelated(self):
        from quant_py.stats import risk_contribution
        rng = np.random.default_rng(3)
        x = rng.normal(0, 0.01, size=(2000, 4))
        rc = risk_contribution(np.full(4, 0.25), x)
        self.assertAlmostEqual(rc.sum(), 1.0, places=12)
        self.assertTrue(np.allclose(rc, 0.25, atol=0.03))

    def test_dsr_falls_as_trials_grow_and_is_half_for_zero_sharpe_single_trial(self):
        from quant_py.stats import deflated_sharpe
        one = deflated_sharpe(0.0, 500, 0.0, 3.0, [0.0])
        self.assertAlmostEqual(one["dsr"], 0.5, places=9)
        few = deflated_sharpe(0.1, 500, 0.0, 3.0, [0.0, 0.02, 0.05])
        many = deflated_sharpe(0.1, 500, 0.0, 3.0, list(np.linspace(-0.05, 0.1, 50)))
        self.assertGreater(few["dsr"], many["dsr"])

    def test_breakeven_none_when_losing_at_zero_cost_and_found_otherwise(self):
        from quant_py.stats import breakeven_bps, with_cost
        idx = pd.bdate_range("2023-01-02", periods=250)
        turn = pd.Series(0.0, index=idx); turn.iloc[::20] = 0.5
        win = pd.Series(0.0008, index=idx); lose = pd.Series(-0.0004, index=idx)
        self.assertIsNone(breakeven_bps(lose, turn, final_target=1.0))
        be = breakeven_bps(win, turn, final_target=1.05)
        self.assertGreater(be, 0)
        self.assertAlmostEqual(float(with_cost(win, turn, be).iloc[-1]), 1.05, places=6)

    def test_config_pin_ignores_the_approval_flags_only(self):
        from quant_py.research import config_pin
        a = {"x": 1, "thesis_confirmed_by_user": False, "limits_approved_by_user": False}
        self.assertEqual(config_pin(a), config_pin({**a, "thesis_confirmed_by_user": True, "limits_approved_by_user": True}))
        self.assertNotEqual(config_pin(a), config_pin({**a, "x": 2}))
