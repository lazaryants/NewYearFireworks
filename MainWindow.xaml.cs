
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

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
        private readonly FireworkSurface surface;
        private readonly FireworkAudio audio;

        private double previousTime;

        public MainWindow()
        {
            InitializeComponent();

            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;

            audio = new FireworkAudio();

            surface = new FireworkSurface(audio)
            {
                IsHitTestVisible = false
            };

            Content = surface;

            SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;

                int style = GetWindowLong(hwnd, GWL_EXSTYLE);

                SetWindowLong(hwnd, GWL_EXSTYLE,
                    style | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
            };

            Loaded += (s, e) =>
            {
                clock.Start();
                CompositionTarget.Rendering += RenderFrame;
            };

            Closed += (s, e) =>
            {
                CompositionTarget.Rendering -= RenderFrame;
                clock.Stop();
                audio.Dispose();
            };
        }

        private void RenderFrame(object sender, EventArgs e)
        {
            double time = clock.Elapsed.TotalSeconds;

            if (time >= 5.0)
            {
                Close();
                return;
            }

            double dt = Math.Min(time - previousTime, 0.05);
            previousTime = time;

            surface.Update(time, dt);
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

        public FireworkSurface(FireworkAudio audio)
        {
            this.audio = audio;

            // Optional single-effect preview: --effect=Ring (etc.).
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (!arg.StartsWith("--effect=", StringComparison.OrdinalIgnoreCase))
                    continue;

                BurstKind parsed;
                if (Enum.TryParse(arg.Substring(9), true, out parsed) &&
                    Enum.IsDefined(typeof(BurstKind), parsed))
                    previewKind = parsed;
            }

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
}
