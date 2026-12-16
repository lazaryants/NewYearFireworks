
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Threading;
using System.IO;
using System.Xml.Serialization;

namespace NewYearFireworks
{
    public partial class MainWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex, int dwNewLong);

        private readonly Stopwatch clock = new Stopwatch();
        private readonly Action<double, double> updateEffect;
        private readonly FireworkAudio audio;
        private readonly BrandSurface brandSurface;
        private readonly HolidayChime chime;
        private FrameworkElement effectSurface;
        private readonly DispatcherTimer watchdog = new DispatcherTimer();
        private readonly Stopwatch startupClock = new Stopwatch();
        private System.Threading.EventWaitHandle previewStop;

        private double previousTime;
        private readonly double duration;
        private readonly System.Windows.Forms.Screen screen;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter,
            int x, int y, int cx, int cy, uint flags);

        private void PlaceOnScreen()
        {
            var bounds = screen.Bounds;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                SetWindowPos(hwnd, new IntPtr(-1), bounds.X, bounds.Y,
                    bounds.Width, bounds.Height, 0x0010 | 0x0200);
        }

        public MainWindow() : this(ProgramSettings.FromArguments(Environment.GetCommandLineArgs()))
        {
        }

        internal MainWindow(ProgramSettings settings)
            : this(settings, System.Windows.Forms.Screen.PrimaryScreen, true)
        {
        }

        internal MainWindow(ProgramSettings settings, System.Windows.Forms.Screen target, bool playAudio)
        {
            InitializeComponent();
            screen = target;
            duration = settings.DurationSeconds;

            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;

            if (!string.IsNullOrEmpty(settings.PreviewId))
                previewStop = System.Threading.EventWaitHandle.OpenExisting(PreviewEventName(settings.PreviewId));

            string requested = settings.Effect;
            string requestedBrand = settings.Brand;

            BrandKind brand;
            if (!Enum.TryParse(requestedBrand, true, out brand) ||
                !Enum.IsDefined(typeof(BrandKind), brand))
                brand = BrandKind.None;

            // Preserve the individual firework previews. Sports is an
            // additional family, automatically matched to the selected brand.
            HolidayKind holiday;
            bool isHoliday = Enum.TryParse(requested, true, out holiday) &&
                Enum.IsDefined(typeof(HolidayKind), holiday);

            if (string.IsNullOrEmpty(requested) ||
                string.Equals(requested, "Random", StringComparison.OrdinalIgnoreCase))
            {
                int choice = new Random().Next(brand == BrandKind.None ? 9 : 11);
                isHoliday = choice >= 4;
                if (isHoliday)
                    holiday = choice >= 9 ? HolidayKind.Sports : (HolidayKind)(choice - 4);
            }

            if (isHoliday)
            {
                if (holiday == HolidayKind.Sports)
                {
                    SportsSurface surface = new SportsSurface(brand);
                    effectSurface = surface;
                    updateEffect = surface.Update;
                }
                else
                {
                    HolidaySurface surface = new HolidaySurface(holiday);
                    effectSurface = surface;
                    updateEffect = surface.Update;
                }
                if (playAudio && settings.SoundEnabled && settings.MusicVolume > 0)
                    chime = new HolidayChime(holiday, settings.MusicVolume);
            }
            else
            {
                audio = new FireworkAudio(
                    playAudio && settings.SoundEnabled ? settings.LaunchVolume / 100.0 : 0,
                    playAudio && settings.SoundEnabled ? settings.BurstVolume / 100.0 : 0);
                FireworkSurface surface = new FireworkSurface(audio, requested);
                effectSurface = surface;
                updateEffect = surface.Update;
            }

            effectSurface.IsHitTestVisible = false;
            System.Windows.Controls.Grid layers = new System.Windows.Controls.Grid
            {
                IsHitTestVisible = false
            };
            layers.Children.Add(effectSurface);

            if (brand != BrandKind.None)
            {
                brandSurface = new BrandSurface(brand, isHoliday && holiday == HolidayKind.Greeting);
                brandSurface.IsHitTestVisible = false;
                layers.Children.Add(brandSurface);
            }
            Content = layers;
            ProgramLog.Write("NewYearFireworks: effect=" +
                (isHoliday ? holiday.ToString() : (requested ?? "Fireworks")) +
                "; brand=" + (brandSurface == null ? "None" : brand.ToString()));

            SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;

                int style = GetWindowLong(hwnd, GWL_EXSTYLE);

                SetWindowLong(hwnd, GWL_EXSTYLE,
                    style | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
                PlaceOnScreen();
            };

            Loaded += (s, e) =>
            {
                PlaceOnScreen();
                // Start the animation clock only after the overlay has
                // a renderable viewport, not while WPF is still laying it out.
                CompositionTarget.Rendering += RenderFrame;
                startupClock.Start();
                watchdog.Interval = TimeSpan.FromMilliseconds(250);
                watchdog.Tick += WatchdogTick;
                watchdog.Start();
            };

            Closed += (s, e) =>
            {
                CompositionTarget.Rendering -= RenderFrame;
                watchdog.Stop();
                watchdog.Tick -= WatchdogTick;
                startupClock.Stop();
                clock.Stop();
                if (audio != null) audio.Dispose();
                if (chime != null) chime.Dispose();
                if (previewStop != null) { previewStop.Dispose(); previewStop = null; }
            };
        }

        internal static string PreviewEventName(string id)
        {
            return @"Local\NewYearFireworks-preview-" + id;
        }

        private void WatchdogTick(object sender, EventArgs e)
        {
            if (previewStop != null && previewStop.WaitOne(0))
            {
                Close();
                return;
            }
            if ((clock.IsRunning && clock.Elapsed.TotalSeconds >= duration) ||
                (!clock.IsRunning && startupClock.Elapsed.TotalSeconds >= 10.0))
            {
                ProgramLog.Write("NewYearFireworks: preview watchdog closing overlay");
                Close();
            }
        }

        private void RenderFrame(object sender, EventArgs e)
        {
            if (!IsVisible || effectSurface.ActualWidth <= 0 ||
                effectSurface.ActualHeight <= 0)
                return;

            if (!clock.IsRunning)
            {
                clock.Start();
                if (chime != null) chime.Play();
            }

            double actualTime = clock.Elapsed.TotalSeconds;

            if (actualTime >= duration)
            {
                Close();
                return;
            }

            // Effects share their original five-second timeline, stretched to the chosen duration.
            double time = actualTime * 5.0 / duration;
            double dt = Math.Min(time - previousTime, 0.05);
            previousTime = time;

            updateEffect(time, dt);
            if (brandSurface != null) brandSurface.Update(time);
        }
    }

    public class FireworkSurface : FrameworkElement
    {
        private readonly Random random = new Random();
        private readonly FireworkAudio audio;

        private readonly List<Particle> particles =
            new List<Particle>();

        private readonly List<Rocket> rockets =
            new List<Rocket>();

        private readonly Color[] colors =
        {
            Color.FromRgb(255, 70, 90),
            Color.FromRgb(255, 195, 50),
            Color.FromRgb(65, 160, 255),
            Color.FromRgb(70, 255, 140),
            Color.FromRgb(200, 90, 255),
            Color.FromRgb(255, 135, 40),
            Color.FromRgb(100, 240, 255),
            Color.FromRgb(255, 235, 180),
            Color.FromRgb(235, 156, 28),
            Color.FromRgb(255, 205, 85)
        };

        private readonly SolidColorBrush[] brushes;
        private readonly RadialGradientBrush[] glows;
        private readonly Pen[] trailPens;

        private const int TrailSamples = 10;
        private const double TrailSampleInterval = 0.032;
        private const int MaxParticles = 2200;
        private readonly Pen[,] particleTrailPens;
        private readonly List<BurstKind> burstBag = new List<BurstKind>();
        private readonly BurstKind? previewKind;
        private int launches;

        private enum BurstKind
        {
            Chrysanthemum, Willow, Palm, Ring, Cascade, Glitter
        }

        private BurstKind NextBurstKind()
        {
            if (previewKind.HasValue)
                return previewKind.Value;

            if (burstBag.Count == 0)
                burstBag.AddRange((BurstKind[])Enum.GetValues(typeof(BurstKind)));

            int index = random.Next(burstBag.Count);
            BurstKind kind = burstBag[index];
            burstBag.RemoveAt(index);
            return kind;
        }

        private double nextLaunch = 0.05;
        private double elapsed;

        private class Particle
        {
            public double X, Y;
            public double VX, VY;
            public double Life, MaxLife;
            public double Size;
            public double Gravity, Drag, TrailLength;
            public double TwinklePhase, TwinkleRate;
            public double SplitAt = -1;
            public int ColorIndex;
            public readonly Point[] Trail = new Point[TrailSamples];
            public int TrailHead, TrailCount;
            public double TrailClock;

            public void RecordPosition()
            {
                TrailHead = (TrailHead + 1) % TrailSamples;
                Trail[TrailHead] = new Point(X, Y);
                TrailCount = Math.Min(TrailCount + 1, TrailSamples);
            }
        }

        private class Rocket
        {
            public double StartX, StartY;
            public double TargetX, TargetY;
            public double Age, Duration;
            public int ColorIndex;
            public BurstKind Kind;
        }

        public FireworkSurface(FireworkAudio audio, string requested = null)
        {
            this.audio = audio;

            BurstKind parsed;
            if (Enum.TryParse(requested, true, out parsed) &&
                Enum.IsDefined(typeof(BurstKind), parsed))
                previewKind = parsed;

            brushes = new SolidColorBrush[colors.Length];
            glows = new RadialGradientBrush[colors.Length];
            trailPens = new Pen[colors.Length];
            particleTrailPens = new Pen[colors.Length, TrailSamples];

            for (int i = 0; i < colors.Length; i++)
            {
                Color c = colors[i];

                brushes[i] = new SolidColorBrush(c);
                brushes[i].Freeze();

                glows[i] = new RadialGradientBrush(
                    Color.FromArgb(95, c.R, c.G, c.B),
                    Color.FromArgb(0, c.R, c.G, c.B));

                glows[i].Freeze();

                trailPens[i] = new Pen(brushes[i], 1.8);
                trailPens[i].StartLineCap = PenLineCap.Round;
                trailPens[i].EndLineCap = PenLineCap.Round;
                trailPens[i].Freeze();

                for (int j = 0; j < TrailSamples; j++)
                {
                    double strength = 1.0 - (double)j / TrailSamples;
                    SolidColorBrush trailBrush = new SolidColorBrush(
                        Color.FromArgb((byte)(220 * strength), c.R, c.G, c.B));
                    trailBrush.Freeze();
                    Pen pen = new Pen(trailBrush, 0.6 + 1.2 * strength);
                    pen.StartLineCap = PenLineCap.Round;
                    pen.EndLineCap = PenLineCap.Round;
                    pen.Freeze();
                    particleTrailPens[i, j] = pen;
                }
            }
        }

        private double Scale
        {
            get { return Math.Max(0.5, ActualHeight / 900.0); }
        }

        public void Update(double time, double dt)
        {
            elapsed = time;

            if (ActualWidth <= 0 || ActualHeight <= 0)
                return;

            // Запуск ракет со случайными интервалами.
            if (time >= nextLaunch && time < 3.0 &&
                launches < (previewKind.HasValue ? 1 : 4))
            {
                LaunchRocket();
                nextLaunch = time + 0.66 + random.NextDouble() * 0.12;
            }

            // Движение ракет.
            for (int i = rockets.Count - 1; i >= 0; i--)
            {
                Rocket r = rockets[i];

                r.Age += dt;

                if (r.Age >= r.Duration)
                {
                    Explode(r.TargetX, r.TargetY, r.ColorIndex, r.Kind);
                    rockets.RemoveAt(i);
                }
            }

            // Физика частиц после взрыва.
            // Per-particle physics; new cascade sparks start on the next frame.
            for (int i = particles.Count - 1; i >= 0; i--)
            {
                Particle p = particles[i];

                p.Life -= dt;

                if (p.Life <= 0)
                {
                    particles.RemoveAt(i);
                    continue;
                }

                p.TrailClock += dt;
                if (p.TrailClock >= TrailSampleInterval * p.TrailLength)
                {
                    p.RecordPosition();
                    p.TrailClock %= TrailSampleInterval * p.TrailLength;
                }

                double drag = Math.Exp(-p.Drag * dt);
                p.VX *= drag;
                p.VY *= drag;
                p.VY += p.Gravity * Scale * dt;

                p.X += p.VX * dt;
                p.Y += p.VY * dt;

                if (p.SplitAt >= 0 && p.MaxLife - p.Life >= p.SplitAt)
                {
                    p.SplitAt = -1;
                    if (elapsed < 4.15)
                        SpawnSecondary(p);
                }
            }

            InvalidateVisual();
        }

        private void LaunchRocket()
        {
            // Separate the bursts horizontally and vertically instead of
            // piling them up in the same region.
            double[] lanes = { 0.24, 0.76, 0.50, 0.23 };
            double[] levels = { 0.31, 0.36, 0.23, 0.55 };
            int slot = launches++;
            double lane = lanes[slot % lanes.Length];
            double level = levels[slot % levels.Length];
            if (previewKind.HasValue)
            {
                lane = 0.5;
                level = 0.34;
            }

            audio.PlayLaunch();
            rockets.Add(new Rocket
            {
                StartX = ActualWidth * Math.Max(0.08, Math.Min(0.92,
                    lane + (random.NextDouble() - 0.5) * 0.22)),

                StartY = ActualHeight + 15,

                TargetX = ActualWidth * (lane +
                    (previewKind.HasValue ? 0 : (random.NextDouble() - 0.5) * 0.07)),

                TargetY = ActualHeight * (level +
                    (previewKind.HasValue ? 0 : (random.NextDouble() - 0.5) * 0.08)),

                Duration = 0.55 + random.NextDouble() * 0.35,

                ColorIndex = random.Next(8),
                Kind = NextBurstKind()
            });
        }

        private void Explode(double x, double y, int colorIndex, BurstKind kind)
        {
            audio.PlayExplosion();

            int count = random.Next(180, 280);
            double power = (330 + random.NextDouble() * 125) * Scale;
            double rotation = random.NextDouble() * Math.PI * 2;
            double ringTilt = 0.68 + random.NextDouble() * 0.30;
            double palmSpread = 1.35 + random.NextDouble() * 0.15;
            int branches = random.Next(5, 8);

            switch (kind)
            {
                case BurstKind.Willow: count = 110; power *= 0.85; break;
                case BurstKind.Palm: count = branches * 6; power *= 1.15; break;
                case BurstKind.Ring: count = 96; power *= 1.15; break;
                case BurstKind.Cascade: count = 36; power *= 1.0; break;
                case BurstKind.Glitter: count = 230; power *= 0.8; break;
            }

            for (int i = 0; i < count && particles.Count < MaxParticles; i++)
            {
                double angle = random.NextDouble() * Math.PI * 2;
                double speed = power * (0.25 + random.NextDouble() * 0.75);
                double life = 1.0 + random.NextDouble() * 1.5;
                double size = (1.2 + random.NextDouble() * 1.6) * Scale;
                int c = random.NextDouble() < 0.85 ? colorIndex : random.Next(8);
                double gravity = 110, drag = 0.9, trailLength = 0.65;
                double twinkle = 0, splitAt = -1;
                double vx = Math.Cos(angle) * speed;
                double vy = Math.Sin(angle) * speed;

                switch (kind)
                {
                    case BurstKind.Willow:
                        c = random.NextDouble() < 0.7 ? 8 : 9;
                        // A broad umbrella opens upward and bends into a golden curtain.
                        angle = -Math.PI + random.NextDouble() * Math.PI;
                        speed = power * (0.62 + random.NextDouble() * 0.38);
                        vx = Math.Cos(angle) * speed;
                        vy = Math.Sin(angle) * speed * 0.64 - 50 * Scale;
                        gravity = 285;
                        drag = 0.95;
                        life = 2.15 + random.NextDouble() * 0.65;
                        trailLength = 1.7;
                        size *= 0.68;
                        break;

                    case BurstKind.Palm:
                        int branch = i % branches;
                        angle = -Math.PI / 2 + palmSpread *
                            (2.0 * branch / (branches - 1) - 1.0);
                        angle += (random.NextDouble() - 0.5) * 0.045;
                        speed = power * (0.89 + random.NextDouble() * 0.11);
                        vx = Math.Cos(angle) * speed;
                        vy = Math.Sin(angle) * speed;
                        c = random.NextDouble() < 0.68 ? 8 : colorIndex;
                        gravity = 390;
                        drag = 0.65;
                        life = 1.65 + random.NextDouble() * 0.65;
                        trailLength = 1.65;
                        size *= 1.35;
                        break;

                    case BurstKind.Ring:
                        angle = Math.PI * 2 * i / count;
                        speed = power * (0.985 + random.NextDouble() * 0.03);
                        double rx = Math.Cos(angle) * speed;
                        double ry = Math.Sin(angle) * speed * ringTilt;
                        vx = rx * Math.Cos(rotation) - ry * Math.Sin(rotation);
                        vy = rx * Math.Sin(rotation) + ry * Math.Cos(rotation);
                        gravity = 55;
                        drag = 1.05;
                        life = 1.35 + random.NextDouble() * 0.45;
                        c = colorIndex;
                        size *= 0.88;
                        trailLength = 0.20;
                        break;

                    case BurstKind.Cascade:
                        if (i < 7)
                        {
                            splitAt = 0.58 + random.NextDouble() * 0.22;
                            size *= 1.55;
                            vx = Math.Cos(rotation + i * Math.PI * 2 / 7) * power;
                            vy = Math.Sin(rotation + i * Math.PI * 2 / 7) * power;
                            life = 1.3;
                        }
                        else
                        {
                            // Keep the first burst sparse so its satellites stand out.
                            vx *= 0.35;
                            vy *= 0.35;
                            life = 0.55 + random.NextDouble() * 0.25;
                            size *= 0.70;
                        }
                        break;

                    case BurstKind.Glitter:
                        twinkle = 1.0 + random.NextDouble() * 1.6;
                        c = random.NextDouble() < 0.55 ? 7 : colorIndex;
                        size *= 0.65;
                        trailLength = 0.20;
                        life = 1.65 + random.NextDouble() * 0.75;
                        break;
                }

                AddParticle(x, y, vx, vy, life, size, c, gravity, drag,
                    trailLength, twinkle, splitAt);
            }
        }

        private void AddParticle(double x, double y, double vx, double vy,
            double life, double size, int colorIndex, double gravity,
            double drag, double trailLength, double twinkle, double splitAt)
        {
            if (particles.Count >= MaxParticles)
                return;

            Particle p = new Particle
            {
                X = x, Y = y, VX = vx, VY = vy,
                Life = life, MaxLife = life, Size = size,
                ColorIndex = colorIndex, Gravity = gravity, Drag = drag,
                TrailLength = trailLength, TwinkleRate = twinkle,
                TwinklePhase = random.NextDouble() * Math.PI * 2,
                SplitAt = splitAt
            };
            p.RecordPosition();
            particles.Add(p);
        }

        private void SpawnSecondary(Particle parent)
        {
            int count = random.Next(32, 45);
            int colorIndex = random.NextDouble() < 0.65 ? 9 : parent.ColorIndex;

            // Small visual bursts; no extra audio, to preserve the tested volume.
            for (int i = 0; i < count; i++)
            {
                double angle = random.NextDouble() * Math.PI * 2;
                double speed = (90 + random.NextDouble() * 125) * Scale;
                AddParticle(parent.X, parent.Y,
                    parent.VX * 0.12 + Math.Cos(angle) * speed,
                    parent.VY * 0.12 + Math.Sin(angle) * speed,
                    0.45 + random.NextDouble() * 0.65,
                    (0.9 + random.NextDouble() * 0.85) * Scale,
                    colorIndex, 100, 1.1, 0.8, 2.5, -1);
            }
            parent.Life = Math.Min(parent.Life, 0.12);
        }

        private Point RocketPosition(Rocket r, double progress)
        {
            progress = Math.Max(0, Math.Min(1, progress));

            double eased = 1 - Math.Pow(1 - progress, 1.5);

            return new Point(
                r.StartX + (r.TargetX - r.StartX) * eased,
                r.StartY + (r.TargetY - r.StartY) * eased);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);

            // Плавное исчезновение в конце салюта.
            double fade = Math.Max(0,
                Math.Min(1, (5.0 - elapsed) / 0.6));

            dc.PushOpacity(fade);

            // Отрисовка летящих ракет.
            foreach (Rocket r in rockets)
            {
                double progress = r.Age / r.Duration;

                Point head = RocketPosition(r, progress);
                Point tail = RocketPosition(r, progress - 0.07);

                dc.DrawLine(
                    trailPens[r.ColorIndex], tail, head);

                dc.DrawEllipse(
                    glows[r.ColorIndex], null,
                    head, 12 * Scale, 12 * Scale);

                dc.DrawEllipse(
                    Brushes.White, null,
                    head, 2.3 * Scale, 2.3 * Scale);
            }

            // Отрисовка искр и светящихся шлейфов.
            foreach (Particle p in particles)
            {
                double alpha = Math.Pow(
                    Math.Max(0, p.Life / p.MaxLife), 0.7);

                Point head = new Point(p.X, p.Y);

                if (p.TwinkleRate > 0)
                {
                    double phase = p.TwinklePhase +
                        (p.MaxLife - p.Life) * p.TwinkleRate * Math.PI * 2;
                    alpha *= 0.65 + 0.35 * Math.Sin(phase);
                }

                dc.PushOpacity(alpha);

                Point last = head;
                int visibleSamples = p.TrailLength < 0.3
                    ? Math.Min(2, p.TrailCount) : p.TrailCount;
                for (int j = 0; j < visibleSamples; j++)
                {
                    int index = (p.TrailHead - j + TrailSamples) % TrailSamples;
                    Point sample = p.Trail[index];
                    if (sample != last)
                        dc.DrawLine(particleTrailPens[p.ColorIndex, j], sample, last);
                    last = sample;
                }

                dc.DrawEllipse(
                    glows[p.ColorIndex], null,
                    head, p.Size * 2.2, p.Size * 2.2);

                dc.DrawEllipse(
                    Brushes.Black, null,
                    head, p.Size + 0.45, p.Size + 0.45);

                dc.DrawEllipse(
                    brushes[p.ColorIndex], null,
                    head, p.Size, p.Size);

                if (alpha > 0.65)
                {
                    dc.DrawEllipse(
                        Brushes.White, null,
                        head, p.Size * 0.4, p.Size * 0.4);
                }

                dc.Pop();
            }

            dc.Pop();
        }
    }

    internal enum HolidayKind
    {
        Snow, Confetti, GoldenRain, Santa, Greeting, Sports
    }

    // Lightweight, resolution-independent vector effects. All drawing stays
    // inside the same non-activating transparent overlay.
    internal sealed class HolidaySurface : FrameworkElement
    {
        private readonly HolidayKind kind;
        private readonly Random random = new Random();
        private readonly List<FestiveParticle> particles = new List<FestiveParticle>();
        private readonly SolidColorBrush[] palette =
        {
            Brush(235, 57, 82), Brush(232, 167, 29), Brush(38, 147, 245),
            Brush(30, 178, 112), Brush(168, 75, 222), Brush(255, 118, 42),
            Brush(22, 179, 189)
        };

        private static readonly SolidColorBrush Gold = Brush(247, 193, 68);
        private static readonly SolidColorBrush PaleGold = Brush(255, 238, 172);
        private static readonly SolidColorBrush DarkGold = Brush(155, 88, 16);
        private static readonly SolidColorBrush Dark = Brush(39, 45, 65);
        private static readonly SolidColorBrush Ice = Brush(215, 239, 255);
        private static readonly SolidColorBrush Red = Brush(190, 31, 51);
        private static readonly SolidColorBrush LightRed = Brush(238, 58, 74);
        private static readonly SolidColorBrush Brown = Brush(154, 92, 50);
        private static readonly SolidColorBrush Cream = Brush(255, 221, 182);
        private static readonly Pen SnowOutline = MakePen(Brush(84, 119, 153), 2.1);
        private static readonly Pen SnowWhite = MakePen(Brushes.White, 1.1);
        private static readonly Pen Outline = MakePen(Dark, 1.35);
        private static readonly Pen GoldPen = MakePen(Gold, 2.5);
        private static readonly Pen ReindeerPen = MakePen(Brown, 3.5);
        private static readonly Pen AntlerPen = MakePen(DarkGold, 1.7);
        private static readonly Pen Reins = MakePen(DarkGold, 1.1);
        private static readonly Pen RainTail = MakePen(Brush(201, 130, 25), 1.5);
        private static readonly Pen TextOutline = MakePen(Dark, 3.0);
        private readonly DrawingGroup snowflake;
        private Geometry greetingTitle, greetingSubtitle;
        private double textWidth, textHeight;
        private double elapsed;

        private sealed class FestiveParticle
        {
            public double X, Y, VX, VY, Size, Angle, Spin, Phase;
            public int Color, Shape;
        }

        public HolidaySurface(HolidayKind kind)
        {
            this.kind = kind;
            snowflake = BuildSnowflake();

            int count = kind == HolidayKind.Snow ? 115 :
                        kind == HolidayKind.Confetti ? 155 :
                        kind == HolidayKind.GoldenRain ? 115 :
                        kind == HolidayKind.Greeting ? 28 : 25;

            for (int i = 0; i < count; i++)
            {
                particles.Add(new FestiveParticle
                {
                    X = random.NextDouble(),
                    Y = -0.25 + random.NextDouble() * 1.25,
                    VX = -0.035 + random.NextDouble() * 0.07,
                    VY = 0.10 + random.NextDouble() * 0.24,
                    Size = 3 + random.NextDouble() * 9,
                    Angle = random.NextDouble() * 360,
                    Spin = -110 + random.NextDouble() * 220,
                    Phase = random.NextDouble() * Math.PI * 2,
                    Color = random.Next(palette.Length),
                    Shape = random.Next(3)
                });
            }
        }

        private static SolidColorBrush Brush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static Pen MakePen(Brush brush, double thickness)
        {
            Pen pen = new Pen(brush, thickness);
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
            pen.Freeze();
            return pen;
        }

        private static Geometry Polygon(params Point[] points)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext ctx = geometry.Open())
            {
                ctx.BeginFigure(points[0], true, true);
                for (int i = 1; i < points.Length; i++)
                    ctx.LineTo(points[i], true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        private static void Line(DrawingContext dc, Pen pen,
            double x1, double y1, double x2, double y2)
        {
            dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
        }

        private static void Oval(DrawingContext dc, Brush brush, Pen pen,
            double x, double y, double rx, double ry)
        {
            dc.DrawEllipse(brush, pen, new Point(x, y), rx, ry);
        }

        private static void Star(DrawingContext dc, Brush brush, Pen pen,
            double x, double y, double radius)
        {
            Point[] points = new Point[8];
            for (int i = 0; i < points.Length; i++)
            {
                double a = i * Math.PI / 4 - Math.PI / 2;
                double r = i % 2 == 0 ? radius : radius * 0.28;
                points[i] = new Point(x + Math.Cos(a) * r, y + Math.Sin(a) * r);
            }
            dc.DrawGeometry(brush, pen, Polygon(points));
        }

        private static DrawingGroup BuildSnowflake()
        {
            DrawingGroup drawing = new DrawingGroup();
            using (DrawingContext dc = drawing.Open())
            {
                foreach (Pen pen in new[] { SnowOutline, SnowWhite })
                {
                    for (int i = 0; i < 6; i++)
                    {
                        dc.PushTransform(new RotateTransform(i * 60));
                        Line(dc, pen, 0, 0, 0, -10);
                        Line(dc, pen, 0, -5.5, -3.1, -8.3);
                        Line(dc, pen, 0, -5.5, 3.1, -8.3);
                        dc.Pop();
                    }
                }
            }
            drawing.Freeze();
            return drawing;
        }

        public void Update(double time, double dt)
        {
            elapsed = time;
            if (ActualWidth <= 0 || ActualHeight <= 0)
                return;

            foreach (FestiveParticle p in particles)
            {
                if (kind == HolidayKind.Snow)
                {
                    p.X += (p.VX + 0.023 * Math.Sin(time * 1.6 + p.Phase)) * dt;
                    p.Y += p.VY * 0.45 * dt;
                    p.Angle += p.Spin * 0.12 * dt;
                }
                else if (kind == HolidayKind.Confetti)
                {
                    p.X += (p.VX + 0.035 * Math.Sin(time * 3 + p.Phase)) * dt;
                    p.Y += p.VY * 1.15 * dt;
                    p.Angle += p.Spin * dt;
                }
                else if (kind == HolidayKind.GoldenRain)
                {
                    p.X += p.VX * 0.16 * dt;
                    p.Y += p.VY * 1.75 * dt;
                }
                if (p.X < -0.05) p.X += 1.1;
                if (p.X > 1.05) p.X -= 1.1;
                if (p.Y > 1.05) p.Y -= 1.15;
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double scale = Math.Max(0.5, Math.Min(w / 1400.0, h / 850.0));
            double fade = Math.Max(0, Math.Min(1,
                Math.Min(elapsed / 0.40, (5.0 - elapsed) / 0.65)));

            dc.PushOpacity(fade);
            switch (kind)
            {
                case HolidayKind.Snow:
                    foreach (FestiveParticle p in particles)
                    {
                        if (p.Y < -0.04 || p.Y > 1.04) continue;
                        dc.PushTransform(new TranslateTransform(p.X * w, p.Y * h));
                        dc.PushTransform(new RotateTransform(p.Angle));
                        double size = p.Size * scale / 8.0;
                        dc.PushTransform(new ScaleTransform(size, size));
                        dc.PushOpacity(0.62 + 0.25 * (1 + Math.Sin(p.Phase)) / 2);
                        if (p.Shape == 0)
                            Oval(dc, Ice, SnowOutline, 0, 0, 2.3, 2.3);
                        else
                            dc.DrawDrawing(snowflake);
                        dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
                    }
                    break;

                case HolidayKind.Confetti:
                    foreach (FestiveParticle p in particles)
                    {
                        if (p.Y < -0.04 || p.Y > 1.04) continue;
                        double size = p.Size * scale * 0.9;
                        double flip = 0.25 + 0.75 * Math.Abs(Math.Cos(elapsed * 5 + p.Phase));
                        dc.PushTransform(new TranslateTransform(p.X * w, p.Y * h));
                        dc.PushTransform(new RotateTransform(p.Angle));
                        if (p.Shape == 0)
                            dc.DrawRoundedRectangle(palette[p.Color], Outline,
                                new Rect(-size * flip, -size * 0.45, size * 2 * flip, size * 0.9),
                                1.3, 1.3);
                        else if (p.Shape == 1)
                            Oval(dc, palette[p.Color], Outline, 0, 0, size * flip * 0.55, size * 0.55);
                        else
                            dc.DrawGeometry(palette[p.Color], Outline, Polygon(
                                new Point(0, -size), new Point(size * flip, size),
                                new Point(-size * flip, size)));
                        dc.Pop(); dc.Pop();
                    }
                    break;

                case HolidayKind.GoldenRain:
                    foreach (FestiveParticle p in particles)
                    {
                        if (p.Y < -0.04 || p.Y > 1.04) continue;
                        double x = p.X * w, y = p.Y * h;
                        double size = p.Size * scale * 0.45;
                        dc.PushOpacity(0.55 + 0.4 * (1 + Math.Sin(elapsed * 2 + p.Phase)) / 2);
                        Line(dc, RainTail, x - p.VX * 30 * scale, y - size * 4.5, x, y);
                        Star(dc, PaleGold, RainTail, x, y, size);
                        dc.Pop();
                    }
                    break;

                case HolidayKind.Santa:
                    DrawSantaFlight(dc, w, h);
                    break;

                case HolidayKind.Greeting:
                    DrawGreeting(dc, w, h, scale);
                    break;
            }
            dc.Pop();
        }

        private void DrawGreeting(DrawingContext dc, double w, double h, double scale)
        {
            // Cache outlined vector text, rebuilding only if the viewport changes.
            if (greetingTitle == null || w != textWidth || h != textHeight)
            {
                textWidth = w; textHeight = h;
                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                Typeface titleFace = new Typeface(new FontFamily("Segoe UI"),
                    FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                Typeface subFace = new Typeface(new FontFamily("Segoe UI"),
                    FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                FormattedText title = new FormattedText("С Новым 2027 годом!",
                    System.Globalization.CultureInfo.GetCultureInfo("ru-RU"),
                    FlowDirection.LeftToRight, titleFace, Math.Max(20, Math.Min(86 * scale, w / 15)),
                    Gold, dpi);
                FormattedText sub = new FormattedText("Счастья, здоровья и удачи!",
                    System.Globalization.CultureInfo.GetCultureInfo("ru-RU"),
                    FlowDirection.LeftToRight, subFace, 32 * scale, PaleGold, dpi);
                greetingTitle = title.BuildGeometry(new Point((w - title.Width) / 2, h * 0.40));
                greetingSubtitle = sub.BuildGeometry(new Point((w - sub.Width) / 2, h * 0.40 + title.Height + 13 * scale));
                greetingTitle.Freeze(); greetingSubtitle.Freeze();
            }
            foreach (FestiveParticle p in particles)
            {
                double a = p.Phase + elapsed * 0.22;
                double x = w * 0.5 + Math.Cos(a) * w * (0.26 + p.Size * 0.009);
                double y = h * 0.47 + Math.Sin(a) * h * (0.14 + p.Size * 0.009);
                dc.PushOpacity(0.55 + 0.35 * (1 + Math.Sin(elapsed * 2 + p.Phase)) / 2);
                Star(dc, PaleGold, RainTail, x, y, p.Size * scale);
                dc.Pop();
            }
            dc.DrawGeometry(Gold, TextOutline, greetingTitle);
            dc.DrawGeometry(Brushes.White, TextOutline, greetingSubtitle);
        }

        private void DrawSantaFlight(DrawingContext dc, double w, double h)
        {
            // The entire sleigh and reindeer cross the screen within five seconds.
            double scale = Math.Min(w * 0.48 / 350.0, h * 0.30 / 125.0);
            if (scale <= 0) return;
            double t = Math.Max(0, Math.Min(1, elapsed / 5.0));
            double x = -360 * scale + (w + 380 * scale) * t;
            double y = h * 0.35 + Math.Sin(t * Math.PI * 2) * h * 0.045;
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new ScaleTransform(scale, scale));

            // A fading trail of small golden stars follows the sleigh.
            for (int i = 0; i < particles.Count; i++)
            {
                FestiveParticle p = particles[i];
                double trailX = -8 - i * 5.0;
                double trailY = 55 + Math.Sin(p.Phase + elapsed * 2) * (8 + i * 0.7);
                dc.PushOpacity(0.8 * (1.0 - i / (double)particles.Count));
                Star(dc, PaleGold, RainTail, trailX, trailY, 2.2 + p.Size * 0.22);
                dc.Pop();
            }

            // Curved sleigh runners and the red sleigh.
            dc.DrawGeometry(null, GoldPen, Geometry.Parse("M 7,92 Q 15,103 39,103 L 107,103 Q 129,103 135,87 Q 137,80 130,80"));
            Line(dc, GoldPen, 29, 84, 29, 102);
            Line(dc, GoldPen, 91, 83, 91, 102);

            // Gift sack, seated Father Frost and hat.
            Oval(dc, Brush(112, 58, 36), Outline, 29, 52, 22, 29);
            dc.DrawRoundedRectangle(palette[2], Outline, new Rect(11, 19, 19, 20), 2, 2);
            Line(dc, GoldPen, 20, 19, 20, 39);
            dc.DrawRoundedRectangle(palette[3], Outline, new Rect(30, 24, 19, 21), 2, 2);
            Line(dc, GoldPen, 30, 33, 49, 33);
            Oval(dc, Red, Outline, 67, 63, 25, 25);
            Oval(dc, Cream, Outline, 71, 28, 14, 15);
            Oval(dc, Brushes.White, Outline, 70, 43, 15, 18);
            Oval(dc, Cream, null, 82, 33, 6, 4);
            Oval(dc, Dark, null, 77, 25, 1.5, 1.5);
            dc.DrawGeometry(LightRed, Outline, Polygon(new Point(54, 21),
                new Point(62, -1), new Point(82, 4), new Point(90, 23)));
            dc.DrawRoundedRectangle(Brushes.White, Outline, new Rect(53, 19, 38, 8), 4, 4);
            Oval(dc, Brushes.White, Outline, 72, 0, 6, 6);
            Line(dc, Outline, 78, 58, 100, 47);
            Oval(dc, LightRed, Outline, 96, 50, 13, 7);
            Oval(dc, Brushes.White, Outline, 108, 46, 6, 5);

            dc.DrawGeometry(Red, Outline, Geometry.Parse(
                "M 4,54 Q 25,72 71,70 L 116,58 Q 130,52 131,64 L 117,86 Q 109,94 82,94 L 27,94 Q 8,91 4,54 Z"));
            dc.DrawGeometry(null, GoldPen, Geometry.Parse(
                "M 9,66 Q 33,80 76,78 Q 106,75 121,65"));

            // Two animated reindeer and harnesses.
            Line(dc, Reins, 109, 46, 208, 45);
            Line(dc, Reins, 109, 48, 303, 42);
            DrawReindeer(dc, 169, 37, elapsed * 8.5);
            DrawReindeer(dc, 263, 29, elapsed * 8.5 + 1.3);
            dc.Pop(); dc.Pop();
        }

        private static void DrawReindeer(DrawingContext dc, double x, double y, double phase)
        {
            dc.PushTransform(new TranslateTransform(x, y));
            Oval(dc, Brown, Outline, 22, 20, 25, 12);
            Oval(dc, Cream, null, 29, 24, 14, 5);
            Line(dc, ReindeerPen, 1, 18, -7, 9);
            Line(dc, ReindeerPen, 37, 18, 47, 1);
            Oval(dc, Brown, Outline, 49, 2, 10, 10);
            Oval(dc, Brown, Outline, 58, 5, 9, 5);
            Oval(dc, LightRed, Outline, 66, 5, 3, 3);
            Oval(dc, Dark, null, 52, -1, 1.6, 1.6);
            dc.DrawGeometry(Brown, Outline, Polygon(new Point(43, -4),
                new Point(35, -10), new Point(40, 1)));
            for (int i = 0; i < 2; i++)
            {
                double ax = 45 + i * 7;
                Line(dc, AntlerPen, ax, -6, ax - 3, -23);
                Line(dc, AntlerPen, ax - 2, -15, ax - 9, -21);
                Line(dc, AntlerPen, ax - 2, -17, ax + 5, -25);
            }
            for (int i = 0; i < 4; i++)
            {
                double hip = i < 2 ? 9 : 36;
                double swing = Math.Sin(phase + i * Math.PI * 0.8) * 11;
                Line(dc, ReindeerPen, hip, 28, hip + swing, 40);
                Line(dc, ReindeerPen, hip + swing, 40, hip + swing * 1.6 + 5, 49);
            }
            Line(dc, GoldPen, 41, 10, 43, 24);
            Oval(dc, Gold, Outline, 43, 25, 3, 3);
            dc.Pop();
        }
    }


    internal enum BrandKind
    {
        None, Arena76, Padel, Volleyball, Beach, Curling
    }

    // Text-based branding, independent of the chosen animation. These are
    // provisional colors and labels, not official logo artwork.
    internal sealed class BrandSurface : FrameworkElement
    {
        private readonly string brandName;
        private readonly SolidColorBrush accent;
        private readonly bool greeting;
        private Geometry nameGeometry, wishGeometry;
        private double lastWidth, lastHeight, lastDpi;
        private double elapsed;
        private Rect accentRect;
        private static readonly Pen OuterStroke = FrozenPen(Color.FromArgb(225, 24, 31, 44), 3.4);
        private static readonly Pen InnerStroke = FrozenPen(Color.FromArgb(215, 24, 31, 44), 2.1);

        public BrandSurface(BrandKind kind, bool greeting)
        {
            this.greeting = greeting;
            Color color;
            switch (kind)
            {
                case BrandKind.Padel:
                    brandName = "Арена-Падел"; color = Color.FromRgb(89, 221, 135); break;
                case BrandKind.Volleyball:
                    brandName = "Арена-Волейбол"; color = Color.FromRgb(255, 189, 71); break;
                case BrandKind.Beach:
                    brandName = "Арена-Пляж"; color = Color.FromRgb(255, 151, 82); break;
                case BrandKind.Curling:
                    brandName = "Арена-Керлинг"; color = Color.FromRgb(131, 211, 255); break;
                default:
                    brandName = "Арена76"; color = Color.FromRgb(248, 205, 102); break;
            }
            accent = new SolidColorBrush(color);
            accent.Freeze();
        }

        private static Pen FrozenPen(Color color, double width)
        {
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            Pen pen = new Pen(brush, width);
            pen.LineJoin = PenLineJoin.Round;
            pen.Freeze();
            return pen;
        }

        public void Update(double time)
        {
            elapsed = time;
            InvalidateVisual();
        }

        private void EnsureGeometry(double w, double h)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (nameGeometry != null && lastWidth == w &&
                lastHeight == h && lastDpi == dpi)
                return;

            lastWidth = w; lastHeight = h; lastDpi = dpi;
            double scale = Math.Min(w / 1400.0, h / 850.0);
            double size = Math.Max(12, Math.Min(44 * scale, w / 21));
            var culture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
            Typeface face = new Typeface(new FontFamily("Segoe UI"),
                FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            FormattedText name = new FormattedText(brandName, culture,
                FlowDirection.LeftToRight, face, size, accent, dpi);

            // For the dedicated greeting the main congratulation is already
            // centered; the branding stays beneath it, as with other effects.
            double y = h * 0.79;
            double nameX = (w - name.Width) / 2;
            nameGeometry = name.BuildGeometry(new Point(nameX, y));
            nameGeometry.Freeze();
            accentRect = new Rect(w * 0.5 - size * 0.55, y - size * 0.17,
                size * 1.1, Math.Max(1.5, size * 0.065));

            string message = greeting ? "Поздравляем!" : "С Новым 2027 годом!";
            FormattedText wish = new FormattedText(message, culture,
                FlowDirection.LeftToRight, face, size * 0.52, Brushes.White, dpi);
            wishGeometry = wish.BuildGeometry(new Point((w - wish.Width) / 2,
                y + name.Height + size * 0.1));
            wishGeometry.Freeze();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            EnsureGeometry(w, h);
            double fade = Math.Max(0, Math.Min(1,
                Math.Min(elapsed / 0.55, (5.0 - elapsed) / 0.65)));
            dc.PushOpacity(fade);
            dc.DrawRoundedRectangle(accent, InnerStroke, accentRect, 2, 2);
            dc.DrawGeometry(accent, OuterStroke, nameGeometry);
            dc.DrawGeometry(Brushes.White, InnerStroke, wishGeometry);
            dc.Pop();
        }
    }


    // A short original festive chime generated as PCM in memory. No external
    // files, no changes to Windows volume, and no sound on the firework path.
    internal sealed class HolidayChime : IDisposable
    {
        private System.IO.MemoryStream stream;
        private System.Media.SoundPlayer player;

        public HolidayChime(HolidayKind kind, int volume = 35)
        {
            try
            {
                const int rate = 22050;
                const int length = rate * 4;
                double[] samples = new double[length];
                // Original short motifs, not recordings of existing songs.
                int[][] motifs =
                {
                    new[] { 72, 79, 76, 81, 79, 84 },
                    new[] { 76, 72, 79, 81, 76, 84 },
                    new[] { 79, 76, 81, 84, 79, 86 },
                    new[] { 72, 76, 79, 74, 81, 79, 84 },
                    new[] { 67, 74, 76, 79, 81, 84 },
                    new[] { 72, 76, 74, 79, 76, 84 }
                };
                int[] notes = motifs[(int)kind];
                double step = kind == HolidayKind.Santa ? 0.32 : 0.40;
                for (int n = 0; n < notes.Length; n++)
                {
                    int start = (int)((0.12 + n * step) * rate);
                    double f = 440 * Math.Pow(2, (notes[n] - 69) / 12.0);
                    for (int k = 0; k < rate * 1.1 && start + k < length; k++)
                    {
                        double t = k / (double)rate;
                        double a = Math.Min(1, t / 0.012) * Math.Exp(-4.8 * t);
                        double bell = Math.Sin(2 * Math.PI * f * t) +
                            0.22 * Math.Sin(2 * Math.PI * f * 2.01 * t) * Math.Exp(-5 * t) +
                            0.10 * Math.Sin(2 * Math.PI * f * 3.0 * t) * Math.Exp(-8 * t);
                        samples[start + k] += 0.16 * (Math.Max(0, Math.Min(100, volume)) / 35.0) * a * bell;
                    }
                }
                stream = new System.IO.MemoryStream();
                using (var writer = new System.IO.BinaryWriter(stream, System.Text.Encoding.ASCII, true))
                {
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                    writer.Write(36 + length * 2);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                    writer.Write(16); writer.Write((short)1); writer.Write((short)1);
                    writer.Write(rate); writer.Write(rate * 2);
                    writer.Write((short)2); writer.Write((short)16);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                    writer.Write(length * 2);
                    for (int k = 0; k < length; k++)
                    {
                        double value = Math.Max(-1, Math.Min(1, samples[k]));
                        writer.Write((short)(value * 32767));
                    }
                }
                stream.Position = 0;
                player = new System.Media.SoundPlayer(stream);
                player.Load();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Holiday chime: " + ex.Message);
                Dispose();
            }
        }

        public void Play()
        {
            try { if (player != null) player.Play(); }
            catch (Exception ex) { Debug.WriteLine("Holiday chime: " + ex.Message); }
        }

        public void Dispose()
        {
            if (player != null)
            {
                try { player.Stop(); } catch (Exception) { }
                player.Dispose();
                player = null;
            }
            if (stream != null) { stream.Dispose(); stream = null; }
        }
    }

    internal sealed class SportsSurface : FrameworkElement
    {
        private readonly BrandKind brand;
        private readonly Random random = new Random();
        private readonly List<SportObject> objects = new List<SportObject>();
        private double elapsed;
        private static readonly Brush Ink = B(35, 48, 64);
        private static readonly Brush Yellow = B(244, 196, 55);
        private static readonly Brush Green = B(202, 225, 63);
        private static readonly Brush Blue = B(43, 112, 205);
        private static readonly Brush Red = B(218, 68, 66);
        private static readonly Brush Sand = B(244, 173, 74);
        private static readonly Brush Ice = B(157, 218, 247);
        private static readonly Brush Granite = B(149, 157, 165);
        private static readonly Brush GraniteDark = B(91, 103, 117);
        private static readonly Brush White = B(249, 250, 244);
        private static readonly Pen Edge = P(Ink, 1.5);
        private static readonly Pen Seam = P(White, 2.2);
        private static readonly Pen IceLine = P(Ice, 2);
        private static readonly Pen GoldLine = P(Sand, 1.5);
        private static readonly Pen DarkLine = P(Ink, 3);
        private static readonly Geometry PadelSeam = G("M -17,-18 C 9,-12 9,12 -17,18 M 17,-18 C -9,-12 -9,12 17,18");
        private static readonly Geometry Panel = G("M 0,0 C -9,-7 -10,-17 0,-25 A 25,25 0 0 1 23,10 C 11,2 5,1 0,0 Z");
        private static readonly Geometry PanelLine = G("M 0,0 C -9,-7 -10,-17 0,-25");
        private static readonly Geometry Handle = G("M -12,-7 L -12,-15 Q -12,-18 -8,-18 L 12,-18 L 12,-12 L -5,-12 L -5,-7 Z");

        private sealed class SportObject
        {
            public BrandKind Kind;
            public double X, Start, Speed, Size, Phase, Spin;
        }

        public SportsSurface(BrandKind brand)
        {
            this.brand = brand;
            bool mixed = brand == BrandKind.Arena76 || brand == BrandKind.None;
            int count = brand == BrandKind.Curling ? 4 :
                        brand == BrandKind.Padel ? 18 : mixed ? 13 : 12;
            BrandKind[] kinds = { BrandKind.Padel, BrandKind.Volleyball,
                BrandKind.Beach, BrandKind.Curling };
            for (int n = 0; n < count; n++)
            {
                BrandKind kind = mixed ? kinds[n % kinds.Length] : brand;
                objects.Add(new SportObject
                {
                    Kind = kind,
                    X = 0.09 + random.NextDouble() * 0.82,
                    Start = n * 0.11 - 0.55,
                    Speed = 0.85 + random.NextDouble() * 0.45,
                    Size = (kind == BrandKind.Padel ? 0.58 : 1.0) *
                        (0.72 + random.NextDouble() * 0.60),
                    Phase = random.NextDouble() * Math.PI * 2,
                    Spin = (random.NextDouble() < 0.5 ? -1 : 1) *
                        (45 + random.NextDouble() * 100)
                });
            }
        }

        private static Brush B(byte r, byte g, byte b)
        {
            SolidColorBrush bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
            bsh.Freeze();
            return bsh;
        }

        private static Pen P(Brush brush, double width)
        {
            Pen pen = new Pen(brush, width);
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
            pen.Freeze();
            return pen;
        }

        private static Geometry G(string data)
        {
            Geometry g = Geometry.Parse(data);
            g.Freeze();
            return g;
        }

        private static void Line(DrawingContext dc, Pen pen,
            double x1, double y1, double x2, double y2)
        {
            dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
        }

        private static void Oval(DrawingContext dc, Brush brush, Pen pen,
            double x, double y, double rx, double ry)
        {
            dc.DrawEllipse(brush, pen, new Point(x, y), rx, ry);
        }

        public void Update(double time, double dt)
        {
            elapsed = time;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double scale = Math.Max(0.45, Math.Min(w / 1400, h / 850));
            double fade = Math.Max(0, Math.Min(1,
                Math.Min(elapsed / 0.25, (5 - elapsed) / 0.65)));
            dc.PushOpacity(fade);

            if (brand == BrandKind.Curling)
            {
                double t = Math.Max(0, Math.Min(1, elapsed / 4.5));
                double x = w * (-0.16 + 1.30 * (1 - Math.Pow(1 - t, 1.25)));
                double y = h * 0.48;
                dc.PushTransform(new TranslateTransform(x, y));
                dc.PushTransform(new ScaleTransform(scale * 1.6, scale * 1.6));
                for (int j = 0; j < 6; j++)
                {
                    dc.PushOpacity((6 - j) / 9.0);
                    Line(dc, IceLine, -36 - j * 18, 6 + j % 2 * 7, -20 - j * 18, 6 + j % 2 * 7);
                    dc.Pop();
                }
                DrawStone(dc, Red);
                DrawSweeper(dc, 69, -31, elapsed * 10, Blue);
                DrawSweeper(dc, 115, 25, elapsed * 10 + 1.5, Red);
                dc.Pop(); dc.Pop();
            }

            for (int i = 0; i < objects.Count; i++)
            {
                SportObject p = objects[i];
                double age = elapsed - p.Start;
                if (age < 0) continue;
                double x, y;
                if (p.Kind == BrandKind.Curling)
                {
                    // Sliding stones, with visibly slower speed than falling balls.
                    x = w * (-0.1 + (age * (0.18 + 0.035 * p.Speed)) % 1.2);
                    y = h * (0.17 + 0.48 * p.X);
                }
                else
                {
                    // Ball drops followed by two damped rebounds, then exits.
                    double a = age * p.Speed;
                    x = w * (p.X + 0.045 * Math.Sin(a * 1.8 + p.Phase));
                    if (a < 1.5)
                        y = h * (-0.08 + 0.94 * Math.Pow(a / 1.5, 2));
                    else if (a < 2.55)
                        y = h * (0.86 - 0.38 * Math.Sin((a - 1.5) / 1.05 * Math.PI));
                    else if (a < 3.3)
                        y = h * (0.86 - 0.16 * Math.Sin((a - 2.55) / 0.75 * Math.PI));
                    else
                        y = h * (0.86 + 0.7 * (a - 3.3));
                }
                if (y > h + 60 * scale || y < -70 * scale) continue;
                dc.PushTransform(new TranslateTransform(x, y));
                double size = scale * p.Size;
                dc.PushTransform(new ScaleTransform(size, size));
                if (p.Kind == BrandKind.Curling)
                {
                    Line(dc, IceLine, -50, 7, -26, 7);
                    Line(dc, IceLine, -70, 13, -30, 13);
                    DrawStone(dc, i % 2 == 0 ? Red : Yellow);
                }
                else
                {
                    dc.PushTransform(new RotateTransform(p.Phase * 50 + age * p.Spin));
                    DrawBall(dc, p.Kind);
                    dc.Pop();
                    if (p.Kind == BrandKind.Beach)
                    {
                        for (int j = 0; j < 4; j++)
                            Oval(dc, Sand, null, -28 - j * 7,
                                -10 + 12 * Math.Sin(age * 4 + j), 1.5, 1.5);
                    }
                }
                dc.Pop(); dc.Pop();
            }
            dc.Pop();
        }

        private static void DrawBall(DrawingContext dc, BrandKind kind)
        {
            if (kind == BrandKind.Padel)
            {
                Oval(dc, Green, Edge, 0, 0, 25, 25);
                dc.DrawGeometry(null, Seam, PadelSeam);
                Oval(dc, White, null, -8, -10, 3, 2);
                return;
            }

            Oval(dc, White, Edge, 0, 0, 25, 25);
            dc.PushClip(new EllipseGeometry(new Point(0, 0), 24.4, 24.4));
            Brush[] panels = kind == BrandKind.Beach ?
                new[] { Sand, Red, Blue } : new[] { Blue, Yellow, Blue };
            for (int i = 0; i < 3; i++)
            {
                dc.PushTransform(new RotateTransform(i * 120));
                dc.DrawGeometry(panels[i], null, Panel);
                dc.DrawGeometry(null, Edge, PanelLine);
                dc.Pop();
            }
            dc.Pop();
            Oval(dc, null, Edge, 0, 0, 25, 25);
        }

        private static void DrawStone(DrawingContext dc, Brush handle)
        {
            Oval(dc, GraniteDark, Edge, 0, 7, 28, 12);
            dc.DrawRectangle(Granite, null, new Rect(-27, -4, 54, 11));
            Oval(dc, Granite, Edge, 0, -4, 28, 12);
            Oval(dc, handle, Edge, 0, -6, 19, 7);
            dc.DrawGeometry(handle, Edge, Handle);
            Line(dc, Seam, -17, -7, -11, -9);
        }

        private static void DrawSweeper(DrawingContext dc, double x, double y, double phase, Brush shirt)
        {
            dc.PushTransform(new TranslateTransform(x, y));
            double step = Math.Sin(phase) * 9;
            Line(dc, DarkLine, 0, 0, -8 + step, 17);
            Line(dc, DarkLine, 0, 0, 10 - step, 17);
            Line(dc, DarkLine, -8 + step, 17, -14 + step, 19);
            Line(dc, DarkLine, 10 - step, 17, 15 - step, 19);
            dc.DrawRoundedRectangle(shirt, Edge, new Rect(-9, -23, 18, 25), 5, 5);
            Oval(dc, White, Edge, 0, -29, 7, 7);
            double sweep = Math.Sin(phase * 0.8) * 10;
            Line(dc, DarkLine, -6, -15, 11, -4);
            Line(dc, DarkLine, 7, -17, 16, -5);
            Line(dc, GoldLine, 9, -9, 29 + sweep, 25);
            dc.DrawRoundedRectangle(Yellow, Edge, new Rect(20 + sweep, 23, 19, 5), 2, 2);
            dc.Pop();
        }
    }


    // Settings are per Windows user; no administrative permissions needed.
    public sealed class ProgramSettings
    {
        public string Brand { get; set; } = "None";
        public string Effect { get; set; } = "Random";
        public bool SoundEnabled { get; set; } = true;
        public int LaunchVolume { get; set; } = 35;
        public int BurstVolume { get; set; } = 75;
        public int MusicVolume { get; set; } = 35;
        public int DurationSeconds { get; set; } = 5;
        public string Monitor { get; set; } = "Primary";
        [XmlIgnore]
        public string PreviewId { get; set; }
        public DateTime StartDate { get; set; } = new DateTime(2026, 12, 25);
        public DateTime EndDate { get; set; } = new DateTime(2027, 1, 15);
        public int MinInterval { get; set; } = 40;
        public int MaxInterval { get; set; } = 80;

        public static readonly string[] Brands =
            { "None", "Arena76", "Padel", "Volleyball", "Beach", "Curling" };
        public static readonly string[] Effects =
            { "Random", "Fireworks", "Chrysanthemum", "Willow", "Palm", "Ring",
              "Cascade", "Glitter", "Snow", "Confetti", "GoldenRain", "Santa",
              "Greeting", "Sports" };

        public static string SettingsPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                    "NewYearFireworks", "settings.xml");
            }
        }

        private static string ValidChoice(string value, string[] allowed)
        {
            foreach (string item in allowed)
                if (string.Equals(item, value, StringComparison.OrdinalIgnoreCase))
                    return item;
            return allowed[0];
        }

        internal void Normalize()
        {
            Brand = ValidChoice(Brand, Brands);
            Effect = ValidChoice(Effect, Effects);
            LaunchVolume = Math.Max(0, Math.Min(100, LaunchVolume));
            BurstVolume = Math.Max(0, Math.Min(100, BurstVolume));
            MusicVolume = Math.Max(0, Math.Min(100, MusicVolume));
            DurationSeconds = Math.Max(3, Math.Min(20, DurationSeconds));
            if (Monitor != "Primary" && Monitor != "All" &&
                !Array.Exists(System.Windows.Forms.Screen.AllScreens, x => x.DeviceName == Monitor))
                Monitor = "Primary";
            MinInterval = Math.Max(1, Math.Min(1440, MinInterval));
            MaxInterval = Math.Max(MinInterval, Math.Min(1440, MaxInterval));
            StartDate = StartDate.Date;
            EndDate = EndDate.Date;
            if (EndDate < StartDate) EndDate = StartDate;
        }

        internal static ProgramSettings FromArguments(string[] args)
        {
            // Explicit command-line previews retain the old standalone defaults.
            ProgramSettings result = new ProgramSettings();
            foreach (string arg in args)
            {
                if (arg.StartsWith("--effect=", StringComparison.OrdinalIgnoreCase))
                    result.Effect = arg.Substring(9);
                else if (arg.StartsWith("--brand=", StringComparison.OrdinalIgnoreCase))
                    result.Brand = arg.Substring(8);
                else if (string.Equals(arg, "--mute", StringComparison.OrdinalIgnoreCase))
                    result.SoundEnabled = false;
                else if (arg.StartsWith("--launch-volume=", StringComparison.OrdinalIgnoreCase))
                {
                    int value;
                    if (int.TryParse(arg.Substring(16), out value)) result.LaunchVolume = value;
                }
                else if (arg.StartsWith("--burst-volume=", StringComparison.OrdinalIgnoreCase))
                {
                    int value;
                    if (int.TryParse(arg.Substring(15), out value)) result.BurstVolume = value;
                }
                else if (arg.StartsWith("--music-volume=", StringComparison.OrdinalIgnoreCase))
                {
                    int value;
                    if (int.TryParse(arg.Substring(15), out value)) result.MusicVolume = value;
                }
                else if (arg.StartsWith("--duration=", StringComparison.OrdinalIgnoreCase))
                {
                    int value;
                    if (int.TryParse(arg.Substring(11), out value)) result.DurationSeconds = value;
                }
                else if (arg.StartsWith("--monitor=", StringComparison.OrdinalIgnoreCase))
                    result.Monitor = arg.Substring(10);
                else if (arg.StartsWith("--preview-id=", StringComparison.OrdinalIgnoreCase))
                {
                    Guid id;
                    if (Guid.TryParseExact(arg.Substring(13), "N", out id))
                        result.PreviewId = id.ToString("N");
                }
            }
            result.Normalize();
            return result;
        }

        internal static ProgramSettings Load(out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(SettingsPath)) return new ProgramSettings();
                using (FileStream file = File.OpenRead(SettingsPath))
                {
                    var serializer = new XmlSerializer(typeof(ProgramSettings));
                    ProgramSettings result = (ProgramSettings)serializer.Deserialize(file);
                    if (result == null) throw new InvalidDataException("Пустой файл настроек.");
                    result.Normalize();
                    return result;
                }
            }
            catch (Exception ex)
            {
                error = "Не удалось прочитать настройки: " + ex.Message;
                return new ProgramSettings();
            }
        }

        internal void Save()
        {
            Normalize();
            string target = SettingsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (FileStream file = File.Create(temp))
                    new XmlSerializer(typeof(ProgramSettings)).Serialize(file, this);
                if (File.Exists(target))
                    File.Replace(temp, target, null);
                else
                    File.Move(temp, target);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal sealed class SettingsWindow : Window
    {
        private static readonly Brush Ink = MakeBrush("#203044");
        private static readonly Brush Secondary = MakeBrush("#52667A");
        private static readonly Brush Accent = MakeBrush("#226C91");
        private static readonly Brush Surface = MakeBrush("#F0F5F8");
        private static readonly Brush BorderBrushColor = MakeBrush("#D9E3EA");
        private readonly ComboBox brandBox;
        private readonly ComboBox effectBox, monitorBox;
        private readonly Slider durationSlider;
        private readonly TextBlock autostartStatus;
        private readonly Button installAutostart, removeAutostart;
        private System.Drawing.Icon largeWindowIcon;
        private readonly CheckBox soundBox;
        private readonly Slider launchSlider, burstSlider, musicSlider;
        private readonly DatePicker startPicker, endPicker;
        private readonly TextBox minBox, maxBox;
        private readonly Button previewButton, stopButton;
        private readonly TextBlock status;
        private readonly TextBlock scheduleStatus;
        private readonly Button scheduleButton, pauseButton;
        private readonly DispatcherTimer scheduleTimer = new DispatcherTimer();
        private readonly Random scheduleRandom = new Random();
        private readonly List<string> automaticBag = new List<string>();
        private string lastAutomaticEffect;
        private System.Drawing.Icon trayIcon;
        private System.Windows.Forms.NotifyIcon tray;
        private System.Windows.Forms.ContextMenuStrip trayMenu;
        private System.Windows.Forms.ToolStripMenuItem trayPause, trayPreview;
        private ProgramSettings activeSchedule;
        private DateTimeOffset? nextRun;
        private bool schedulerEnabled;
        private bool scheduledPreview;
        private bool closing;
        private Process preview;
        private System.Threading.EventWaitHandle stopSignal;
        private readonly DispatcherTimer previewPoll = new DispatcherTimer();
        private DateTime previewStarted;
        private int previewDuration;
        private bool stopRequested;
        private DateTime stopDeadline;
        private ProgramSettings settings;

        public SettingsWindow()
        {
            string loadError;
            settings = ProgramSettings.Load(out loadError);
            Title = "NewYearFireworks — настройки";
            using (Stream stream = Application.GetResourceStream(IconUri).Stream)
            {
                var decoder = new System.Windows.Media.Imaging.IconBitmapDecoder(stream,
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                Icon = decoder.Frames[decoder.Frames.Count - 1];
                foreach (var frame in decoder.Frames)
                    if (frame.PixelWidth > ((System.Windows.Media.Imaging.BitmapSource)Icon).PixelWidth)
                        Icon = frame;
            }
            SourceInitialized += (sender, e) => ApplyNativeWindowIcon();
            Rect work = SystemParameters.WorkArea;
            bool wide = work.Width >= 1000;
            Width = Math.Min(wide ? 1050 : 720, work.Width * 0.94);
            MaxWidth = work.Width;
            MaxHeight = work.Height * 0.96;
            MinWidth = Math.Min(wide ? 900 : 450, Width);
            MinHeight = Math.Min(350, MaxHeight);
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Surface;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            Foreground = Ink;

            DockPanel root = new DockPanel();
            Border header = new Border
            {
                Background = MakeBrush("#183548"),
                Padding = new Thickness(22, 12, 22, 12)
            };
            StackPanel head = new StackPanel();
            head.Children.Add(new TextBlock
            {
                Text = "NewYearFireworks", FontSize = 25, FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });
            head.Children.Add(new TextBlock
            {
                Text = "Праздничные эффекты Windows   ·   v1.0 RC1",
                Foreground = MakeBrush("#C6DEE9"), Margin = new Thickness(0, 5, 0, 0)
            });
            header.Child = head;
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            StackPanel footer = new StackPanel { Margin = new Thickness(14, 5, 14, 8) };
            status = new TextBlock
            {
                Text = loadError ?? "Готово к предпросмотру. Автоматический режим выключен.",
                Foreground = Secondary, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 7)
            };
            footer.Children.Add(status);
            Button save = NewButton("Сохранить настройки", true);
            save.Click += (sender, e) => SaveSettings();
            WrapPanel footerButtons = new WrapPanel { Orientation = Orientation.Horizontal };
            footerButtons.Children.Add(save);
            Button hide = NewButton("Свернуть в трей", false);
            hide.Click += (sender, e) => HideToTray();
            footerButtons.Children.Add(hide);
            Button exit = NewButton("Выход", false);
            exit.Click += (sender, e) => Close();
            footerButtons.Children.Add(exit);
            footer.Children.Add(footerButtons);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            Grid body = new Grid { Margin = new Thickness(14, 9, 14, 2) };
            StackPanel leftColumn = new StackPanel();
            StackPanel rightColumn = wide ? new StackPanel() : leftColumn;
            body.Children.Add(leftColumn);
            if (wide)
            {
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(rightColumn, 2);
                body.Children.Add(rightColumn);
            }
            StackPanel visual = Section(leftColumn, "01  Предпросмотр",
                "Выберите эффект и фирменный профиль. Предпросмотр работает независимо от дат.");
            brandBox = Combo(ProgramSettings.Brands,
                new[] { "Без брендирования", "Арена76", "Арена-Падел",
                    "Арена-Волейбол", "Арена-Пляж", "Арена-Керлинг" }, settings.Brand);
            effectBox = Combo(ProgramSettings.Effects,
                new[] { "Случайный эффект", "Фейерверки — разные виды", "Хризантема",
                    "Золотая ива", "Пальма", "Кольцо", "Каскад", "Мерцающий салют",
                    "Снегопад", "Конфетти", "Золотой дождь", "Дед Мороз",
                    "Новогоднее поздравление", "Спортивный эффект" }, settings.Effect);
            AddField(visual, "Фирменный профиль", brandBox);
            AddField(visual, "Эффект предпросмотра", effectBox);
            var monitorValues = new List<string> { "Primary", "All" };
            var monitorLabels = new List<string> { "Основной монитор", "Все мониторы" };
            foreach (var display in System.Windows.Forms.Screen.AllScreens)
            {
                monitorValues.Add(display.DeviceName);
                monitorLabels.Add(display.DeviceName.Replace(@"\\.\", "") + " — " +
                    display.Bounds.Width + " × " + display.Bounds.Height +
                    (display.Primary ? " (основной)" : ""));
            }
            monitorBox = Combo(monitorValues.ToArray(), monitorLabels.ToArray(), settings.Monitor);
            AddField(visual, "Монитор", monitorBox);
            StackPanel durationPanel = new StackPanel();
            TextBlock durationValue = new TextBlock { Text = settings.DurationSeconds + " сек." };
            durationSlider = new Slider { Minimum = 3, Maximum = 20,
                Value = settings.DurationSeconds, TickFrequency = 1, IsSnapToTickEnabled = true };
            durationPanel.Children.Add(durationValue);
            durationPanel.Children.Add(durationSlider);
            visual.Children.Add(new TextBlock { Text = "Продолжительность эффекта",
                Margin = new Thickness(0, 4, 0, 0) });
            visual.Children.Add(durationPanel);
            WrapPanel buttons = new WrapPanel { Orientation = Orientation.Horizontal };
            previewButton = NewButton("Запустить на " + settings.DurationSeconds + " сек.", true);
            durationSlider.ValueChanged += (sender, e) =>
            {
                int seconds = (int)e.NewValue;
                durationValue.Text = seconds + " сек.";
                previewButton.Content = "Запустить на " + seconds + " сек.";
            };
            stopButton = NewButton("Остановить", false);
            stopButton.IsEnabled = false;
            previewButton.Click += (sender, e) => StartPreview();
            stopButton.Click += (sender, e) => StopPreview();
            buttons.Children.Add(previewButton);
            buttons.Children.Add(stopButton);
            visual.Children.Add(buttons);
            visual.Children.Add(Description("Анимация рисуется поверх рабочего стола и не перехватывает ввод."));

            StackPanel audioPanel = Section(leftColumn, "02  Звуковое сопровождение",
                "Изменения применяются при следующем предпросмотре.");
            soundBox = new CheckBox
            {
                Content = "Включить звук", IsChecked = settings.SoundEnabled,
                Margin = new Thickness(0, 3, 0, 9)
            };
            audioPanel.Children.Add(soundBox);
            launchSlider = AddVolume(audioPanel, "Взлёт ракет", settings.LaunchVolume);
            burstSlider = AddVolume(audioPanel, "Взрывы фейерверков", settings.BurstVolume);
            musicSlider = AddVolume(audioPanel, "Праздничная музыка", settings.MusicVolume);
            soundBox.Checked += (sender, e) => RefreshSound();
            soundBox.Unchecked += (sender, e) => RefreshSound();
            RefreshSound();

            StackPanel schedule = Section(rightColumn, "03  Период работы",
                "Автоматические эффекты запускаются в выбранные даты с новым случайным интервалом.");
            startPicker = new DatePicker { SelectedDate = settings.StartDate };
            endPicker = new DatePicker { SelectedDate = settings.EndDate };
            AddField(schedule, "Дата начала", startPicker);
            AddField(schedule, "Дата окончания (включительно)", endPicker);
            minBox = new TextBox { Text = settings.MinInterval.ToString(), MaxLength = 4 };
            maxBox = new TextBox { Text = settings.MaxInterval.ToString(), MaxLength = 4 };
            AddField(schedule, "Минимальный интервал, минут", minBox);
            AddField(schedule, "Максимальный интервал, минут", maxBox);
            schedule.Children.Add(Description("Интервал: 1–1440 минут. Даты включительно. Автоматический режим использует сохранённый профиль, а эффекты выбирает случайно."));
            StackPanel automatic = Section(rightColumn, "04  Автоматический режим",
                "Случайные эффекты без повторения подряд. Профиль остаётся неизменным.");
            scheduleStatus = new TextBlock
            {
                Text = "Автоматический режим выключен.",
                FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 8)
            };
            automatic.Children.Add(scheduleStatus);
            WrapPanel scheduleButtons = new WrapPanel();
            scheduleButton = NewButton("Включить", true);
            pauseButton = NewButton("Пауза", false);
            pauseButton.IsEnabled = false;
            scheduleButton.Click += (sender, e) => EnableSchedule();
            pauseButton.Click += (sender, e) => PauseSchedule();
            scheduleButtons.Children.Add(scheduleButton);
            scheduleButtons.Children.Add(pauseButton);
            automatic.Children.Add(scheduleButtons);
            automatic.Children.Add(Description("При сворачивании в трей программа продолжает работать. Закрытие окна или «Выход» завершает её."));

            StackPanel startup = Section(rightColumn, "05  Автозагрузка Windows",
                "По желанию: запуск при входе текущего пользователя, со значком в трее. Без прав администратора, если политика Windows разрешает.");
            autostartStatus = new TextBlock { Text = "Проверка регистрации задачи…",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) };
            startup.Children.Add(autostartStatus);
            WrapPanel startupButtons = new WrapPanel();
            installAutostart = NewButton("Включить автозагрузку", true);
            removeAutostart = NewButton("Удалить автозагрузку", false);
            installAutostart.Click += async (sender, e) => await ChangeAutostart(true);
            removeAutostart.Click += async (sender, e) => await ChangeAutostart(false);
            startupButtons.Children.Add(installAutostart);
            startupButtons.Children.Add(removeAutostart);
            startup.Children.Add(startupButtons);
            startup.Children.Add(Description("Используется текущий путь EXE. Перед включением поместите Release-версию в постоянный каталог."));
            Loaded += async (sender, e) => await RefreshAutostart();

            ScrollViewer scroll = new ScrollViewer
            {
                Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            root.Children.Add(scroll);
            Content = root;
            previewPoll.Interval = TimeSpan.FromMilliseconds(200);
            previewPoll.Tick += PollPreview;
            scheduleTimer.Interval = TimeSpan.FromSeconds(1);
            scheduleTimer.Tick += (sender, e) => ScheduleTick();
            CreateTray();
            scheduleTimer.Start();
            Closing += (sender, e) =>
            {
                closing = true;
                schedulerEnabled = false;
                scheduleTimer.Stop();
                previewPoll.Stop();
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
                if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; }
                if (trayIcon != null) { trayIcon.Dispose(); trayIcon = null; }
                if (preview != null)
                {
                    try
                    {
                        if (stopSignal != null) stopSignal.Set();
                        if (!preview.WaitForExit(1500))
                            preview.Kill();
                    }
                    catch (Exception ex) { ProgramLog.Write(ex.ToString()); }
                    preview.Dispose();
                    preview = null;
                }
                if (stopSignal != null) { stopSignal.Dispose(); stopSignal = null; }
            };
            Closed += (sender, e) => { if (largeWindowIcon != null) largeWindowIcon.Dispose(); };
            PreviewKeyDown += (sender, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape && preview != null)
                { StopPreview(); e.Handled = true; }
            };
        }

        private static Brush MakeBrush(string hex)
        {
            SolidColorBrush brush = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static TextBlock Description(string text)
        {
            return new TextBlock
            {
                Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Secondary,
                FontSize = 12, Margin = new Thickness(0, 3, 0, 5)
            };
        }

        private static StackPanel Section(StackPanel body, string title, string description)
        {
            StackPanel content = new StackPanel();
            content.Children.Add(new TextBlock
            {
                Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold,
                Foreground = Ink
            });
            content.Children.Add(Description(description));
            body.Children.Add(new Border
            {
                Background = Brushes.White, BorderBrush = BorderBrushColor,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(13, 9, 13, 8),
                Margin = new Thickness(0, 0, 0, 8), Child = content
            });
            return content;
        }

        private static ComboBox Combo(string[] values, string[] labels, string selected)
        {
            ComboBox box = new ComboBox { MinHeight = 31, Padding = new Thickness(5) };
            for (int i = 0; i < values.Length; i++)
            {
                ComboBoxItem item = new ComboBoxItem { Content = labels[i], Tag = values[i] };
                box.Items.Add(item);
                if (values[i] == selected) box.SelectedIndex = i;
            }
            if (box.SelectedIndex < 0) box.SelectedIndex = 0;
            return box;
        }

        private static string Value(ComboBox box)
        {
            return (string)((ComboBoxItem)box.SelectedItem).Tag;
        }

        private static void AddField(StackPanel parent, string label, Control control)
        {
            Grid row = new Grid { Margin = new Thickness(0, 2, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            TextBlock text = new TextBlock
            {
                Text = label, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0)
            };
            control.MinHeight = 29;
            Grid.SetColumn(control, 1);
            row.Children.Add(text);
            row.Children.Add(control);
            parent.Children.Add(row);
        }

        private static Button NewButton(string title, bool primary)
        {
            return new Button
            {
                Content = title, Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 5, 8, 2),
                Background = primary ? Accent : Brushes.White,
                Foreground = primary ? Brushes.White : Ink,
                BorderBrush = primary ? Accent : BorderBrushColor,
                BorderThickness = new Thickness(1), FontWeight = FontWeights.SemiBold
            };
        }

        private static Slider AddVolume(StackPanel parent, string label, int value)
        {
            Grid row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            TextBlock text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Slider slider = new Slider
            {
                Minimum = 0, Maximum = 100, Value = value, TickFrequency = 5,
                IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center
            };
            TextBlock number = new TextBlock
            {
                Text = value + "%", TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            slider.ValueChanged += (sender, e) => number.Text = ((int)e.NewValue) + "%";
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(number, 2);
            row.Children.Add(text); row.Children.Add(slider); row.Children.Add(number);
            parent.Children.Add(row);
            return slider;
        }

        private void RefreshSound()
        {
            launchSlider.IsEnabled = burstSlider.IsEnabled = musicSlider.IsEnabled =
                soundBox.IsChecked == true;
        }

        private ProgramSettings ReadPreview()
        {
            return new ProgramSettings
            {
                Brand = Value(brandBox), Effect = Value(effectBox),
                SoundEnabled = soundBox.IsChecked == true,
                LaunchVolume = (int)launchSlider.Value,
                BurstVolume = (int)burstSlider.Value,
                MusicVolume = (int)musicSlider.Value,
                DurationSeconds = (int)durationSlider.Value,
                Monitor = Value(monitorBox)
            };
        }

        private ProgramSettings ReadFullSettings()
        {
            int min, max;
            if (!startPicker.SelectedDate.HasValue || !endPicker.SelectedDate.HasValue ||
                endPicker.SelectedDate.Value.Date < startPicker.SelectedDate.Value.Date)
            {
                status.Text = "Проверьте даты: окончание не может быть раньше начала.";
                return null;
            }
            if (!int.TryParse(minBox.Text, out min) || !int.TryParse(maxBox.Text, out max) ||
                min < 1 || max > 1440 || max < min)
            {
                status.Text = "Проверьте интервалы: от 1 до 1440 минут, максимум не меньше минимума.";
                return null;
            }
            ProgramSettings candidate = ReadPreview();
            candidate.StartDate = startPicker.SelectedDate.Value.Date;
            candidate.EndDate = endPicker.SelectedDate.Value.Date;
            candidate.MinInterval = min;
            candidate.MaxInterval = max;
            return candidate;
        }

        private void SaveSettings()
        {
            ProgramSettings candidate = ReadFullSettings();
            if (candidate == null) return;
            try
            {
                candidate.Save();
                settings = candidate;
                if (schedulerEnabled)
                {
                    if (activeSchedule == null || activeSchedule.Brand != candidate.Brand)
                        automaticBag.Clear();
                    activeSchedule = candidate;
                    PlanNext();
                }
                status.Text = "Настройки сохранены: " + ProgramSettings.SettingsPath;
            }
            catch (Exception ex)
            {
                status.Text = "Не удалось сохранить настройки: " + ex.Message;
            }
        }

        private void StartPreview()
        {
            StartEffect(ReadPreview(), false);
        }

        private void StartEffect(ProgramSettings selected, bool automatic)
        {
            if (preview != null || closing) return;
            scheduledPreview = automatic;
            try
            {
                string id = Guid.NewGuid().ToString("N");
                stopSignal = new System.Threading.EventWaitHandle(false,
                    System.Threading.EventResetMode.ManualReset, MainWindow.PreviewEventName(id));
                string effect = automatic ? ChooseAutomaticEffect(selected.Brand) : selected.Effect;
                string args = "--effect=" + effect + " --brand=" + selected.Brand +
                    " --launch-volume=" + selected.LaunchVolume +
                    " --burst-volume=" + selected.BurstVolume +
                    " --music-volume=" + selected.MusicVolume +
                    " --duration=" + selected.DurationSeconds +
                    " --monitor=" + selected.Monitor +
                    " --preview-id=" + id + (selected.SoundEnabled ? "" : " --mute");
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                ProgramLog.Write("Starting preview: " + args);
                preview = Process.Start(new ProcessStartInfo
                {
                    FileName = exe, Arguments = args, UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                });
                if (preview == null) throw new InvalidOperationException("Процесс не запущен.");
                previewStarted = DateTime.UtcNow;
                previewDuration = selected.DurationSeconds;
                stopRequested = false;
                previewButton.IsEnabled = false;
                stopButton.IsEnabled = true;
                status.Text = automatic ? "Автоматический эффект: " + effect :
                    "Предпросмотр: " + ((ComboBoxItem)effectBox.SelectedItem).Content;
                if (trayPreview != null) trayPreview.Enabled = false;
                previewPoll.Start();
            }
            catch (Exception ex)
            {
                ProgramLog.Write(ex.ToString());
                FinishPreview("Не удалось запустить эффект: " + ex.Message);
            }
        }

        private void StopPreview()
        {
            if (preview == null || stopRequested) return;
            stopRequested = true;
            stopDeadline = DateTime.UtcNow.AddSeconds(2);
            stopButton.IsEnabled = false;
            status.Text = "Остановка предпросмотра…";
            try { if (stopSignal != null) stopSignal.Set(); }
            catch (Exception ex) { ProgramLog.Write(ex.ToString()); }
        }

        private void PollPreview(object sender, EventArgs e)
        {
            if (preview == null) { previewPoll.Stop(); return; }
            try
            {
                if (preview.HasExited)
                {
                    int code = preview.ExitCode;
                    ProgramLog.Write("Preview exited: " + code);
                    FinishPreview(code == 0
                        ? (stopRequested ? "Предпросмотр остановлен." : "Предпросмотр завершён. Можно запустить следующий эффект.")
                        : "Ошибка эффекта (код " + code + "). Журнал: " + ProgramLog.LogPath);
                }
                else if ((stopRequested && DateTime.UtcNow >= stopDeadline) ||
                         DateTime.UtcNow - previewStarted > TimeSpan.FromSeconds(previewDuration + 15))
                {
                    preview.Kill();
                    ProgramLog.Write("Preview forced to stop after timeout");
                    FinishPreview("Предпросмотр остановлен по тайм-ауту. Журнал: " + ProgramLog.LogPath);
                }
            }
            catch (Exception ex)
            {
                ProgramLog.Write(ex.ToString());
                FinishPreview("Ошибка предпросмотра: " + ex.Message);
            }
        }

        private void FinishPreview(string message)
        {
            previewPoll.Stop();
            if (preview != null) { preview.Dispose(); preview = null; }
            if (stopSignal != null) { stopSignal.Dispose(); stopSignal = null; }
            previewButton.IsEnabled = true;
            stopButton.IsEnabled = false;
            status.Text = message;
            if (trayPreview != null) trayPreview.Enabled = true;
            if (scheduledPreview && schedulerEnabled)
                PlanNext();
            scheduledPreview = false;
        }

        internal void StartAtLogon()
        {
            string error;
            ProgramSettings saved = ProgramSettings.Load(out error);
            // Never arm the automatic mode from missing or unreadable settings.
            if (error != null || !File.Exists(ProgramSettings.SettingsPath))
            {
                Show();
                status.Text = error ?? "Настройки отсутствуют. Автоматический режим не включён.";
                return;
            }
            if (DateTime.Today > saved.EndDate) { Close(); return; }
            EnableSchedule();
            if (!schedulerEnabled || tray == null)
            {
                if (!IsVisible) Show();
            }
        }

        private void EnableSchedule()
        {
            if (schedulerEnabled) return;
            ProgramSettings candidate = ReadFullSettings();
            if (candidate == null)
            {
                if (!IsVisible) RestoreFromTray();
                return;
            }
            try
            {
                candidate.Save();
                settings = candidate;
            }
            catch (Exception ex)
            {
                status.Text = "Не удалось сохранить настройки: " + ex.Message;
                if (!IsVisible) RestoreFromTray();
                return;
            }
            activeSchedule = candidate;
            automaticBag.Clear();
            schedulerEnabled = true;
            scheduleButton.IsEnabled = false;
            pauseButton.IsEnabled = true;
            if (trayPause != null) trayPause.Text = "Пауза автоматического режима";
            ProgramLog.Write("Automatic mode enabled");
            PlanNext();
            ScheduleTick();
        }

        private void PauseSchedule()
        {
            schedulerEnabled = false;
            nextRun = null;
            scheduleButton.IsEnabled = true;
            pauseButton.IsEnabled = false;
            if (trayPause != null) trayPause.Text = "Включить автоматический режим";
            if (scheduledPreview) StopPreview();
            scheduleStatus.Text = "Автоматический режим на паузе.";
            UpdateTrayText("NewYearFireworks — пауза");
            ProgramLog.Write("Automatic mode paused");
        }

        private string ChooseAutomaticEffect(string brand)
        {
            if (automaticBag.Count == 0)
            {
                automaticBag.AddRange(new[] { "Fireworks", "Snow", "Confetti",
                    "GoldenRain", "Santa", "Greeting" });
                if (brand != "None") automaticBag.Add("Sports");
            }
            // Sample without replacement; also prevent a repeat at cycle boundaries.
            int index = scheduleRandom.Next(automaticBag.Count);
            if (automaticBag.Count > 1 && automaticBag[index] == lastAutomaticEffect)
                index = (index + 1 + scheduleRandom.Next(automaticBag.Count - 1)) % automaticBag.Count;
            string effect = automaticBag[index];
            automaticBag.RemoveAt(index);
            lastAutomaticEffect = effect;
            return effect;
        }

        private void PlanNext()
        {
            nextRun = null;
            if (!schedulerEnabled || activeSchedule == null) return;
            DateTime today = DateTime.Today;
            if (today < activeSchedule.StartDate || today > activeSchedule.EndDate) return;
            int seconds = scheduleRandom.Next(activeSchedule.MinInterval * 60,
                activeSchedule.MaxInterval * 60 + 1);
            nextRun = DateTimeOffset.Now.AddSeconds(seconds);
            ProgramLog.Write("Next automatic effect: " + nextRun.Value.ToString("o"));
        }

        private void ScheduleTick()
        {
            if (!schedulerEnabled || activeSchedule == null || closing) return;
            DateTime today = DateTime.Today;
            if (today < activeSchedule.StartDate)
            {
                nextRun = null;
                scheduleStatus.Text = "Ожидание даты начала: " + activeSchedule.StartDate.ToString("dd.MM.yyyy");
                UpdateTrayText("NewYearFireworks — ожидание даты начала");
                return;
            }
            if (today > activeSchedule.EndDate)
            {
                schedulerEnabled = false;
                nextRun = null;
                scheduleButton.IsEnabled = true;
                pauseButton.IsEnabled = false;
                if (trayPause != null) trayPause.Text = "Включить автоматический режим";
                scheduleStatus.Text = "Праздничный период завершён.";
                UpdateTrayText("NewYearFireworks — период завершён");
                return;
            }
            if (scheduledPreview && preview != null)
            {
                scheduleStatus.Text = "Сейчас показывается автоматический эффект.";
                return;
            }
            if (!nextRun.HasValue) PlanNext();
            if (!nextRun.HasValue) return;
            DateTimeOffset now = DateTimeOffset.Now;
            if (now >= nextRun.Value && preview == null)
            {
                // A missed interval after sleep/hibernation is not replayed.
                if (now - nextRun.Value > TimeSpan.FromMinutes(2))
                {
                    PlanNext();
                }
                else
                {
                    nextRun = null;
                    StartEffect(activeSchedule, true);
                    return;
                }
            }
            if (!nextRun.HasValue) return;
            TimeSpan remaining = nextRun.Value - now;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            string countdown = string.Format("{0:00}:{1:00}:{2:00}",
                (int)remaining.TotalHours, remaining.Minutes, remaining.Seconds);
            scheduleStatus.Text = nextRun.Value.LocalDateTime.Date > activeSchedule.EndDate
                ? "Следующий интервал выходит за пределы праздничного периода."
                : "Следующий эффект: " + nextRun.Value.LocalDateTime.ToString("dd.MM HH:mm:ss") +
                    "\nДо запуска: " + countdown;
            UpdateTrayText("NewYearFireworks — до запуска " + countdown);
        }

        private void UpdateTrayText(string value)
        {
            if (tray != null && tray.Text != value)
                tray.Text = value.Length > 63 ? value.Substring(0, 63) : value;
        }

        private static readonly Uri IconUri = new Uri("pack://application:,,,/NewYearFireworks;component/Assets/NewYearFireworks.ico", UriKind.Absolute);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

        private void ApplyNativeWindowIcon()
        {
            try
            {
                using (Stream stream = Application.GetResourceStream(IconUri).Stream)
                using (var icon = new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.IconSize))
                    largeWindowIcon = (System.Drawing.Icon)icon.Clone();
                SendMessage(new WindowInteropHelper(this).Handle, 0x0080, new IntPtr(1), largeWindowIcon.Handle);
            }
            catch (Exception ex) { ProgramLog.Write("Window icon: " + ex); }
        }

        private async System.Threading.Tasks.Task RefreshAutostart()
        {
            installAutostart.IsEnabled = removeAutostart.IsEnabled = false;
            try
            {
                bool exists = await System.Threading.Tasks.Task.Run(() => StartupTask.Exists());
                autostartStatus.Text = exists ? "Задача автозагрузки зарегистрирована." : "Задача автозагрузки не найдена.";
            }
            catch (Exception ex) { autostartStatus.Text = "Проверка автозагрузки: " + ex.Message; }
            finally { installAutostart.IsEnabled = removeAutostart.IsEnabled = true; }
        }

        private async System.Threading.Tasks.Task ChangeAutostart(bool enable)
        {
            if (enable)
            {
                ProgramSettings candidate = ReadFullSettings();
                if (candidate == null) return;
                try { candidate.Save(); settings = candidate; }
                catch (Exception ex) { status.Text = "Не удалось сохранить настройки: " + ex.Message; return; }
                if (MessageBox.Show(this, "Разрешить запуск NewYearFireworks при входе в Windows?\nАвтоматические эффекты будут действовать только в заданный период.", "Автозагрузка", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            }
            installAutostart.IsEnabled = removeAutostart.IsEnabled = false;
            try
            {
                await System.Threading.Tasks.Task.Run(() => { if (enable) StartupTask.Install(); else StartupTask.Remove(); });
                autostartStatus.Text = enable ? "Автозагрузка включена." : "Автозагрузка удалена.";
            }
            catch (Exception ex) { autostartStatus.Text = "Ошибка планировщика: " + ex.Message; ProgramLog.Write(ex.ToString()); }
            finally { installAutostart.IsEnabled = removeAutostart.IsEnabled = true; }
        }

        private void CreateTray()
        {
            try
            {
                trayMenu = new System.Windows.Forms.ContextMenuStrip();
                trayMenu.Items.Add("Открыть настройки", null, (s, e) =>
                    Dispatcher.BeginInvoke(new Action(RestoreFromTray)));
                trayPreview = new System.Windows.Forms.ToolStripMenuItem("Показать эффект сейчас");
                trayPreview.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                    StartEffect(ReadPreview(), false)));
                trayMenu.Items.Add(trayPreview);
                trayPause = new System.Windows.Forms.ToolStripMenuItem("Включить автоматический режим");
                trayPause.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (schedulerEnabled) PauseSchedule(); else EnableSchedule();
                }));
                trayMenu.Items.Add(trayPause);
                trayMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                trayMenu.Items.Add("Выход", null, (s, e) => Dispatcher.BeginInvoke(new Action(Close)));
                using (Stream stream = Application.GetResourceStream(IconUri).Stream)
                using (var icon = new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize))
                    trayIcon = (System.Drawing.Icon)icon.Clone();
                tray = new System.Windows.Forms.NotifyIcon
                {
                    Icon = trayIcon,
                    Text = "NewYearFireworks — настройки",
                    ContextMenuStrip = trayMenu,
                    Visible = true
                };
                tray.DoubleClick += (s, e) => Dispatcher.BeginInvoke(new Action(RestoreFromTray));
            }
            catch (Exception ex)
            {
                ProgramLog.Write("Tray initialization: " + ex);
                if (tray != null) { tray.Dispose(); tray = null; }
                if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; }
                if (trayIcon != null) { trayIcon.Dispose(); trayIcon = null; }
                trayPause = trayPreview = null;
            }
        }

        private void HideToTray()
        {
            if (tray == null)
            {
                status.Text = "Системный трей недоступен. Можно свернуть окно обычным способом.";
                return;
            }
            Hide();
        }

        private void RestoreFromTray()
        {
            if (closing) return;
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }
    }

    internal static class StartupTask
    {
        private static string Sid
        {
            get { using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
                return identity.User.Value; }
        }
        private static string Name { get { return "NewYearFireworks-" + Sid; } }

        private static int Run(string arguments, out string output)
        {
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
                Arguments = arguments, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(15000))
                {
                    process.Kill();
                    throw new TimeoutException("Планировщик Windows не ответил.");
                }
                output = (stdout.GetAwaiter().GetResult() + " " + stderr.GetAwaiter().GetResult()).Trim();
                return process.ExitCode;
            }
        }

        internal static bool Exists()
        {
            string output;
            return Run("/Query /TN \"" + Name + "\"", out output) == 0;
        }

        internal static void RemoveIfPresent()
        {
            if (Exists()) Remove();
        }

        internal static void Remove()
        {
            string output;
            if (Run("/Delete /TN \"" + Name + "\" /F", out output) != 0)
                throw new InvalidOperationException(output);
        }

        internal static void Install()
        {
            var ns = (System.Xml.Linq.XNamespace)"http://schemas.microsoft.com/windows/2004/02/mit/task";
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string sid = Sid;
            var doc = new System.Xml.Linq.XDocument(new System.Xml.Linq.XDeclaration("1.0", "UTF-16", null),
                new System.Xml.Linq.XElement(ns + "Task", new System.Xml.Linq.XAttribute("version", "1.2"),
                    new System.Xml.Linq.XElement(ns + "RegistrationInfo",
                        new System.Xml.Linq.XElement(ns + "Description", "NewYearFireworks — праздничные эффекты в интерактивном сеансе")),
                    new System.Xml.Linq.XElement(ns + "Triggers",
                        new System.Xml.Linq.XElement(ns + "LogonTrigger",
                            new System.Xml.Linq.XElement(ns + "Enabled", "true"),
                            new System.Xml.Linq.XElement(ns + "UserId", sid))),
                    new System.Xml.Linq.XElement(ns + "Principals",
                        new System.Xml.Linq.XElement(ns + "Principal", new System.Xml.Linq.XAttribute("id", "CurrentUser"),
                            new System.Xml.Linq.XElement(ns + "UserId", sid),
                            new System.Xml.Linq.XElement(ns + "LogonType", "InteractiveToken"),
                            new System.Xml.Linq.XElement(ns + "RunLevel", "LeastPrivilege"))),
                    new System.Xml.Linq.XElement(ns + "Settings",
                        new System.Xml.Linq.XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                        new System.Xml.Linq.XElement(ns + "DisallowStartIfOnBatteries", "false"),
                        new System.Xml.Linq.XElement(ns + "StopIfGoingOnBatteries", "false"),
                        new System.Xml.Linq.XElement(ns + "ExecutionTimeLimit", "PT0S"),
                        new System.Xml.Linq.XElement(ns + "Enabled", "true")),
                    new System.Xml.Linq.XElement(ns + "Actions", new System.Xml.Linq.XAttribute("Context", "CurrentUser"),
                        new System.Xml.Linq.XElement(ns + "Exec",
                            new System.Xml.Linq.XElement(ns + "Command", exe),
                            new System.Xml.Linq.XElement(ns + "Arguments", "--autostart"),
                            new System.Xml.Linq.XElement(ns + "WorkingDirectory", Path.GetDirectoryName(exe))))));
            string temp = Path.Combine(Path.GetTempPath(), "NewYearFireworks-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                using (var writer = new StreamWriter(temp, false, System.Text.Encoding.Unicode))
                    doc.Save(writer);
                string output;
                if (Run("/Create /TN \"" + Name + "\" /XML \"" + temp + "\" /F", out output) != 0)
                    throw new InvalidOperationException(output);
            }
            finally { try { File.Delete(temp); } catch (Exception) { } }
        }
    }

    internal static class ProgramLog
    {
        internal static string LogPath
        {
            get { return Path.Combine(Path.GetDirectoryName(ProgramSettings.SettingsPath), "preview.log"); }
        }

        internal static void Write(string message)
        {
            try
            {
                string path = LogPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                    " [" + Process.GetCurrentProcess().Id + "] " + message + Environment.NewLine);
            }
            catch (Exception) { }
        }
    }
}
