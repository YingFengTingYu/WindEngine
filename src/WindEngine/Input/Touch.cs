namespace WindEngine.Input
{
    public struct Touch
    {
        public long IdEnt;
        public FPoint Location;
        public FPoint PreviousLocation;
        public int TapCount;
        public double Timestamp;
        public TouchPhase Phase;
    }
}
