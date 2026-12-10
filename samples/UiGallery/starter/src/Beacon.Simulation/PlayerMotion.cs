namespace Beacon.Simulation;

public static class PlayerMotion
{
    public static double Move(double position, int direction, double seconds) =>
        Math.Clamp(position + direction * .55 * seconds, .07, .93);
}
