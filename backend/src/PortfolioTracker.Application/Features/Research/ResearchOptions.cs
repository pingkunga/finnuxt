namespace PortfolioTracker.Application.Features.Research;

// Locked research parameters (single copy for the app). They mirror quant/config/research.json and quant/locks/limits.json;
// WalkForwardConfigDriftTests fails if either file changes without this class. Optional override: configuration section "Research".
// Nothing here comes from the client.
public class ResearchOptions
{
    // engine (research.json -> walkforward / universe / costs)
    public int Lookback { get; set; } = 252;
    public double MaxWeight { get; set; } = 0.20;
    public int MinNames { get; set; } = 5;
    public double BpsPerSide { get; set; } = 20.0;
    public int LagDays { get; set; } = 1;
    public double CashAnnual { get; set; } = 0.02;          // research.json: baselines.cash_annual == risk_free_annual
    public double RiskFreeAnnual { get; set; } = 0.02;
    public int Annualization { get; set; } = 252;
    public int FistaIterations { get; set; } = 5000;
    public int SkipDays { get; set; } = 21;
    public double TiltStrength { get; set; } = 0.5;
    public double MaxFistaResidual { get; set; } = 1e-6;
    public double VarEsAlpha { get; set; } = 0.95;
    public string PrimaryStrategy { get; set; } = "erc";

    // universe coverage rule (loader.coverage_report): 7-day tolerance at both ends and >= 95% of the window's dates
    public int CoverageToleranceDays { get; set; } = 7;
    public double MinCoverage { get; set; } = 0.95;
    public int HolidayRuleMinSymbols { get; set; } = 5;

    // limits derived on TRAIN only (limits.json) and the cooldown of the kill rule
    public double KillDrawdown { get; set; } = 0.333022;
    public int CooldownDays { get; set; } = 21;
    public double CalendarYearLossCap { get; set; } = 0.25;
    public double Var95DailyLimit { get; set; } = 0.012911;
    public double Es95DailyLimit { get; set; } = 0.018068;
    public string BestBaseline { get; set; } = "tdex_gold_60_40";
    public string[] LockedUniverse { get; set; } =
    {
        "AIMCG.BK", "BEM.BK", "CKP.BK", "CPNREIT.BK", "EGCO.BK", "EPG.BK", "LPN.BK", "MAJOR.BK", "OR.BK", "PROSPECT.BK", "PTTGC.BK",
        "ROJNA.BK", "SPRIME.BK", "TFM.BK", "TTB.BK",
    };

    // Baselines. TDEX.BK and GOLD_TH_BAR are public market series, NOT assets of the caller: this is the one designed exception to
    // "price_history is reached only through the Ticker of the caller's own Asset", and the symbols come from here, never from the client.
    // CASH is a synthetic leg (not stored). The research config calls the gold leg "GOLD_TH"; in price_history it is GOLD_TH_BAR.
    public string BenchmarkSymbol { get; set; } = "TDEX.BK";
    public string GoldSymbol { get; set; } = "GOLD_TH_BAR";
    public int MaxBaselineStaleDays { get; set; } = 7;      // a baseline whose last real price is older than this is "unavailable"
    public const string Cash = "CASH";
    public Dictionary<string, Dictionary<string, double>> Baselines { get; set; } = new()
    {
        ["tdex_gold_60_40"] = new() { ["TDEX.BK"] = 0.6, ["GOLD_TH_BAR"] = 0.4 },
        ["tdex_cash_60_40"] = new() { ["TDEX.BK"] = 0.6, [Cash] = 0.4 },
        ["tdex_hold"] = new() { ["TDEX.BK"] = 1.0 },
    };
}
