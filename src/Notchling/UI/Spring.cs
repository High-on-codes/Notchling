namespace Notchling.UI;

/// <summary>A critically-ish damped spring. Everything that moves in the notch rides on one.</summary>
internal struct Spring
{
    public double Value;
    public double Velocity;
    public double Stiffness;
    public double Damping;

    public Spring(double value, double stiffness = 210, double damping = 21)
    {
        Value = value;
        Velocity = 0;
        Stiffness = stiffness;
        Damping = damping;
    }

    public void Step(double target, double dt)
    {
        // Sub-step so a long frame never makes a stiff spring explode.
        int n = dt > 1 / 90.0 ? (int)System.Math.Ceiling(dt * 90) : 1;
        double h = dt / n;
        for (int i = 0; i < n; i++)
        {
            Velocity += ((target - Value) * Stiffness - Velocity * Damping) * h;
            Value += Velocity * h;
        }
    }

    public bool Settled(double target) =>
        System.Math.Abs(Value - target) < 0.05 && System.Math.Abs(Velocity) < 0.05;
}
