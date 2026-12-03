namespace Fixture
{
    public sealed class LinkedWidget
    {
        private readonly int value;

        public LinkedWidget(int value) => this.value = value;

        public int Read() => value + 1;
    }
}
