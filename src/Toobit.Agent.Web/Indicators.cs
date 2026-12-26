namespace Toobit.Agent.Web;

/// <summary>One OHLCV bar. T is unix seconds (open time).</summary>
public readonly record struct Bar(long T, double O, double H, double L, double C, double V);

/// <summary>
/// Standard indicator math over the fetched bar series (shown bars plus a
/// warm-up tail). Points are aligned to bars by index; null = not enough
/// history yet or non-finite.
/// </summary>
public static class Indicators
{
    public static double?[] Sma(IReadOnlyList<Bar> bars, int period)
    {
        var result = new double?[bars.Count];
        if (period <= 0) return result;
        double sum = 0;
        for (var i = 0; i < bars.Count; i++)
        {
            sum += bars[i].C;
            if (i >= period) sum -= bars[i - period].C;
            if (i >= period - 1) result[i] = sum / period;
        }
        return result;
    }

    public static double?[] Ema(IReadOnlyList<Bar> bars, int period)
        => EmaSeries(bars.Select(b => (double?)b.C).ToArray(), period);

    /// <summary>EMA with SMA seeding on a nullable series (nulls pass through).</summary>
    public static double?[] EmaSeries(IReadOnlyList<double?> values, int period)
    {
        var result = new double?[values.Count];
        if (period <= 0) return result;
        var k = 2.0 / (period + 1);
        double? ema = null;
        var seedSum = 0.0;
        var seedCount = 0;
        for (var i = 0; i < values.Count; i++)
        {
            var v = values[i];
            if (v is null) continue;
            if (ema is null)
            {
                seedSum += v.Value;
                seedCount++;
                if (seedCount == period)
                {
                    ema = seedSum / period;
                    result[i] = ema;
                }
            }
            else
            {
                ema = v.Value * k + ema.Value * (1 - k);
                result[i] = ema;
            }
        }
        return result;
    }

    public static (double?[] Upper, double?[] Middle, double?[] Lower) Bollinger(IReadOnlyList<Bar> bars, int period, double mult)
    {
        var middle = Sma(bars, period);
        var upper = new double?[bars.Count];
        var lower = new double?[bars.Count];
        for (var i = period - 1; i < bars.Count; i++)
        {
            double sumSq = 0;
            for (var j = i - period + 1; j <= i; j++)
            {
                var d = bars[j].C - middle[i]!.Value;
                sumSq += d * d;
            }
            var sd = Math.Sqrt(sumSq / period);
            upper[i] = middle[i]!.Value + mult * sd;
            lower[i] = middle[i]!.Value - mult * sd;
        }
        return (upper, middle, lower);
    }

    public static double?[] Vwap(IReadOnlyList<Bar> bars, long anchorSeconds)
    {
        var result = new double?[bars.Count];
        double pv = 0, vol = 0;
        long bucket = long.MinValue;
        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var typical = (b.H + b.L + b.C) / 3.0;
            var cur = anchorSeconds > 0 ? b.T / anchorSeconds : 0;
            if (cur != bucket)
            {
                bucket = cur;
                pv = 0;
                vol = 0;
            }
            pv += typical * b.V;
            vol += b.V;
            if (vol > 0) result[i] = pv / vol;
        }
        return result;
    }

    public static double?[] Rsi(IReadOnlyList<Bar> bars, int period)
    {
        var result = new double?[bars.Count];
        if (period <= 0 || bars.Count <= period) return result;
        double gain = 0, loss = 0;
        for (var i = 1; i <= period; i++)
        {
            var d = bars[i].C - bars[i - 1].C;
            if (d > 0) gain += d; else loss -= d;
        }
        gain /= period;
        loss /= period;
        result[period] = loss == 0 ? 100.0 : 100.0 - 100.0 / (1.0 + gain / loss);
        for (var i = period + 1; i < bars.Count; i++)
        {
            var d = bars[i].C - bars[i - 1].C;
            gain = (gain * (period - 1) + Math.Max(d, 0)) / period;
            loss = (loss * (period - 1) + Math.Max(-d, 0)) / period;
            result[i] = loss == 0 ? 100.0 : 100.0 - 100.0 / (1.0 + gain / loss);
        }
        return result;
    }

    public static (double?[] Macd, double?[] Signal, double?[] Hist) Macd(IReadOnlyList<Bar> bars, int fast = 12, int slow = 26, int signalPeriod = 9)
    {
        var emaFast = Ema(bars, fast);
        var emaSlow = Ema(bars, slow);
        var macd = new double?[bars.Count];
        for (var i = 0; i < bars.Count; i++)
        {
            if (emaFast[i] is not null && emaSlow[i] is not null)
                macd[i] = emaFast[i]!.Value - emaSlow[i]!.Value;
        }
        var signal = EmaSeries(macd, signalPeriod);
        var hist = new double?[bars.Count];
        for (var i = 0; i < bars.Count; i++)
        {
            if (macd[i] is not null && signal[i] is not null)
                hist[i] = macd[i]!.Value - signal[i]!.Value;
        }
        return (macd, signal, hist);
    }

    public static double?[] Atr(IReadOnlyList<Bar> bars, int period)
    {
        var result = new double?[bars.Count];
        if (period <= 0 || bars.Count <= period) return result;
        double atr = 0;
        for (var i = 1; i <= period; i++)
            atr += TrueRange(bars, i);
        atr /= period;
        result[period] = atr;
        for (var i = period + 1; i < bars.Count; i++)
        {
            atr = (atr * (period - 1) + TrueRange(bars, i)) / period;
            result[i] = atr;
        }
        return result;
    }

    private static double TrueRange(IReadOnlyList<Bar> bars, int i)
    {
        var b = bars[i];
        var prevClose = bars[i - 1].C;
        return Math.Max(b.H - b.L, Math.Max(Math.Abs(b.H - prevClose), Math.Abs(b.L - prevClose)));
    }

    public static (double?[] K, double?[] D) Stochastic(IReadOnlyList<Bar> bars, int kPeriod, int dPeriod)
    {
        var raw = new double?[bars.Count];
        for (var i = kPeriod - 1; i < bars.Count; i++)
        {
            var lo = double.MaxValue;
            var hi = double.MinValue;
            for (var j = i - kPeriod + 1; j <= i; j++)
            {
                lo = Math.Min(lo, bars[j].L);
                hi = Math.Max(hi, bars[j].H);
            }
            raw[i] = hi == lo ? 50.0 : (bars[i].C - lo) / (hi - lo) * 100.0;
        }
        var k = SmaSeries(raw, Math.Max(1, dPeriod));
        var d = SmaSeries(k, Math.Max(1, dPeriod));
        return (k, d);
    }

    private static double?[] SmaSeries(IReadOnlyList<double?> values, int period)
    {
        var result = new double?[values.Count];
        if (period <= 0) return result;
        double sum = 0;
        var count = 0;
        var queue = new Queue<double>();
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is null) continue;
            var v = values[i]!.Value;
            queue.Enqueue(v);
            sum += v;
            count++;
            if (queue.Count > period) sum -= queue.Dequeue();
            if (count >= period) result[i] = sum / period;
        }
        return result;
    }
}
