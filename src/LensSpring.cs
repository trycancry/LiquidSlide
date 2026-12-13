using System.Windows.Media;

// The shell stretches independently of the text. Lateral motion never enters
// the vertical pull calculation or shutdown threshold.
internal sealed class LensSpring
{
    public ScaleTransform Scale { get; } = new();
    public double Tension { get; private set; }
    public double Pressure => Math.Clamp(squeeze, 0, 1);
    public double Side => Math.Clamp(side, -1.10, 1.10);
    public bool AtRest => squeeze == 0 && stretch == 0 && squeezeSpeed == 0 && stretchSpeed == 0
                       && side == 0 && sideSpeed == 0;
    private double squeeze, stretch, squeezeSpeed, stretchSpeed;
    private double side, sideSpeed;

    public void Step(double seconds, bool held, double pull, double movement, double deltaX)
    {
        // A quick pull adds an impulse. Stop feeding the spring once released.
        if (held) stretchSpeed += Math.Clamp(Math.Abs(movement) * .063, 0, 12);
        double target = held ? Math.Min(1, Math.Sqrt(pull * 1.6)) : 0;
        double lateral = held ? Math.Tanh(deltaX / 115) : 0;
        double dt = Math.Clamp(seconds, 0, .08);
        // Small integration steps keep the rebound consistent across frame rates.
        while (dt > 0)
        {
            double h = Math.Min(dt, 1.0 / 240);
            // Follow a held pointer promptly. Release keeps the current velocity
            // but uses softer springs so the glass settles over a longer arc.
            Integrate(ref squeeze, ref squeezeSpeed, held ? 1 : 0, h, held ? 40 : 24, .72);
            Integrate(ref stretch, ref stretchSpeed, target, h, held ? 30 : 17, held ? .52 : .59);
            Integrate(ref side, ref sideSpeed, lateral, h, held ? 33 : 16, held ? .61 : .57);
            dt -= h;
        }
        double extension = Math.Clamp(stretch, -.42, 1.55);
        // A smooth magnitude avoids a kink in the shape when crossing center.
        double sideways = Math.Sqrt(Side * Side + .01) - .1;
        Scale.ScaleX = 1 - .026 * squeeze - .046 * extension + .069 * sideways;
        Scale.ScaleY = 1 - .045 * squeeze + .152 * extension - .036 * sideways;
        Tension = Math.Clamp(.24 * squeeze + .64 * extension + .32 * sideways, 0, 1);
    }

    private static void Integrate(ref double position, ref double speed, double goal,
        double dt, double frequency, double damping)
    {
        speed += (frequency * frequency * (goal - position) - 2 * damping * frequency * speed) * dt;
        position += speed * dt;
        if (Math.Abs(position - goal) < .0005 && Math.Abs(speed) < .015)
        {
            position = goal;
            speed = 0;
        }
    }
}
