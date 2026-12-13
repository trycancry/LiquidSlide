using System.Windows.Media.Animation;

// One cycle of an underdamped spring, normalized to start and finish at rest.
// Give the approach more time than the shorter settling motion.
internal sealed class PageReturn : IEasingFunction
{
    internal const double MaxOvershoot = 18;
    private readonly double decay, tail;
    internal TimeSpan Duration { get; }

    internal PageReturn(double offset, double travel)
    {
        double distance = Math.Abs(offset);
        double fraction = Math.Min(1, distance / Math.Max(1, travel));
        Duration = TimeSpan.FromMilliseconds(560 + 340 * Math.Sqrt(fraction));
        double bounce = MaxOvershoot * Math.Tanh(distance / 190);
        // For a half-period attenuation r, the normalized overshoot is r/(1-r).
        double r = distance > .001 ? bounce / (distance + bounce) : .085;
        decay = -2 * Math.Log(r);
        tail = r * r;
    }

    public double Ease(double t)
    {
        const double omega = 2 * Math.PI;
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        // Delay the velocity peak without introducing a pause or a hard stop.
        t *= .53 + .47 * t;
        double wave = Math.Cos(omega * t) + (decay / omega) * Math.Sin(omega * t);
        return (1 - Math.Exp(-decay * t) * wave) / (1 - tail);
    }
}
