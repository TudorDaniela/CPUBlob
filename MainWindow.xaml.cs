using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace CPUBlob
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
        private PerformanceCounter? _cpu;
        private readonly Random _rng = new();
        private DateTime _nextBlink = DateTime.UtcNow.AddSeconds(3);
        private DateTime _blinkUntil = DateTime.MinValue;
        private double _smoothedStress = 0.2;
        private double _phase;
        private ulong _prevIdle, _prevKernel, _prevUser;

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        private static ulong ToUInt64(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;


        public MainWindow()
        {
            InitializeComponent();
            MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
                    DragMove();
            };
            // Try to read CPU usage (may fail on some environments)
            try
            {
                _cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                _cpu.NextValue(); // prime the counter
            }
            catch
            {
                _cpu = null;
            }

            _timer.Tick += (_, __) => Tick();
            _timer.Start();
        }

        private void Tick()
        {
            bool night = DateTime.Now.Hour >= 22 || DateTime.Now.Hour < 7;

            double rawStress = GetSystemStress(); // Step 4 will add this
            _smoothedStress = Lerp(_smoothedStress, rawStress, 0.08); // smoothing
            double stress = _smoothedStress;
            double calm = 1.0 - stress;

            // Blink timing
            var now = DateTime.UtcNow;
            if (now >= _nextBlink)
            {
                _blinkUntil = now.AddMilliseconds(120);
                _nextBlink = now.AddSeconds(2.2 + _rng.NextDouble() * 3.5);
            }
            bool blinking = now < _blinkUntil;

            // Base face: night overrides, blink overrides briefly
            string face =
                night ? "－ᴗ－" :
                stress > 0.78 ? "•᷄ᴗ•᷅" :
                stress > 0.52 ? "•ᴖ•" :
                "•ᴗ•";

            Face.Text = blinking ? "－ －" : face;

            // Motion: wobble (subtle) + breathing (scale)
            _phase += 0.09 + stress * 0.10;

            double wobbleX = Math.Sin(_phase * 1.3) * (0.6 + stress * 2.6);
            double wobbleY = Math.Cos(_phase * 1.1) * (0.6 + stress * 2.2);

            // Breathing: calmer = slower and bigger, stressed = tighter breath
            double breathSpeed = 0.55 + (1 - calm) * 0.45;
            double breath = Math.Sin(_phase * breathSpeed) * (0.012 + calm * 0.010);

            BodyScale.ScaleX = 1.0 + breath;
            BodyScale.ScaleY = 1.0 + breath * 1.15;

            BodyShift.X = wobbleX;
            BodyShift.Y = wobbleY;

            CheekLeftShift.X = wobbleX * 0.7;
            CheekLeftShift.Y = wobbleY * 0.7;

            CheekRightShift.X = wobbleX * 0.7;
            CheekRightShift.Y = wobbleY * 0.7;

            FaceShift.X = wobbleX * 0.35;
            FaceShift.Y = wobbleY * 0.25;

            // Color shift: calm pink -> stressed peach
            Body.Fill = new SolidColorBrush(LerpColor(
                ColorFromHex("#FFD7E8"),
                ColorFromHex("#FFE3C6"),
                stress
            ));

            // Cheeks fade a bit at night
            double cheekAlpha = night ? 0.18 : 0.28;
            CheekLeft.Opacity = cheekAlpha + calm * 0.22;
            CheekRight.Opacity = cheekAlpha + calm * 0.22;

            StatusText.Text = $"{(night ? "sleepy" : "awake")} · CPU {(stress * 100):0}% · {DateTime.Now:HH:mm}";
        }

        private double GetSystemStress()
        {
            if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
                return 0.25;

            ulong idle = ToUInt64(idleFt);
            ulong kernel = ToUInt64(kernelFt);
            ulong user = ToUInt64(userFt);

            // First sample: initialize
            if (_prevKernel == 0 && _prevUser == 0)
            {
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                return 0.25;
            }

            ulong idleDelta = idle - _prevIdle;
            ulong kernelDelta = kernel - _prevKernel;
            ulong userDelta = user - _prevUser;

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;

            ulong total = kernelDelta + userDelta;
            if (total == 0) return 0.0;

            // kernel includes idle, so subtract idle to get "busy"
            double busy = (total - idleDelta) / (double)total;

            // Convert to "stress" curve: emphasize high usage
            busy = Math.Clamp(busy, 0, 1);
            return Math.Pow(busy, 1.35);
        }


        private static double Lerp(double a, double b, double t) => a + (b - a) * t;


        private double GetStress()
        {
            if (_cpu is null) return 0.25; // fallback vibe

            try
            {
                // PerformanceCounter gives CPU percentage 0..100 (approx)
                var cpuPercent = _cpu.NextValue();

                // Convert to stress 0..1, with a nicer curve:
                var t = Math.Clamp(cpuPercent / 100.0, 0, 1);
                // Emphasize high CPU (so 70%+ feels meaningfully “stressed”)
                return Math.Pow(t, 1.35);
            }
            catch
            {
                return 0.25;
            }
        }

        private static System.Windows.Media.Color ColorFromHex(string hex)
            => (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);

        private static System.Windows.Media.Color LerpColor(System.Windows.Media.Color a, System.Windows.Media.Color b, double t)
        {
            byte L(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
            return System.Windows.Media.Color.FromRgb(L(a.R, b.R), L(a.G, b.G), L(a.B, b.B));
        }
    }
}