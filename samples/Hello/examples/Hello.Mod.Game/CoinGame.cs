using WindEngine.Input;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using Hello.Mod;
using WindEngine;

namespace Hello.Mod.Game
{
    internal sealed class CoinGame(AppHostServices services, ScoreRules rules) : Application(services)
    {
        private const int CoinPoints = 10;
        internal const int BarX = 4;
        internal const int BarY = 6;
        internal const int BarWidth = 56;
        internal static readonly Color Ink = new(81, 213, 156);
        internal static readonly Color Background = new(25, 38, 60);

        private bool spaceDown;
        private int pendingCoins;

        public UnauthorizedAccessException? DeniedApi { get; private set; }
        public int LastAward { get; private set; }
        public int TotalScore { get; private set; }

        protected override void OnInitialize() => Input.EventReceived += OnInput;

        private void OnInput(InputEvent input)
        {
            if (input.Kind != InputEventKind.Keyboard || input.KeyboardState is not { } keyboardState)
            {
                return;
            }

            bool pressed = !keyboardState.IsKeyUp(KeyCode.Space);
            if (pressed && !spaceDown)
            {
                pendingCoins++;
            }
            spaceDown = pressed;
        }

        protected override void OnUpdate(TimeSpan elapsed)
        {
            DeniedApi = null;
            while (pendingCoins > 0)
            {
                pendingCoins--;
                try
                {
                    LastAward = rules.Award(CoinPoints);
                    TotalScore += LastAward;
                }
                catch (InvalidOperationException error) when (error.GetBaseException() is UnauthorizedAccessException denied)
                {
                    // A rejected mod action is recoverable. Unhandled frame failures shut down the game.
                    DeniedApi = denied;
                }
            }
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            graphics.Clear(Background);
            graphics.Color = Ink;
            graphics.FillRect(BarX, BarY, Math.Clamp(LastAward, 0, BarWidth), 4);
        }

        protected override void OnDispose() => Input.EventReceived -= OnInput;
    }
}
