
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
            Color.FromRgb(255, 235, 180)
        };

        private readonly SolidColorBrush[] brushes;
        private readonly RadialGradientBrush[] glows;
        private readonly Pen[] trailPens;

        private double nextLaunch = 0.05;
        private double elapsed;

        private class Particle
        {
            public double X, Y;
            public double VX, VY;
            public double Life, MaxLife;
            public double Size;
            public int ColorIndex;
        }

        private class Rocket
        {
            public double StartX, StartY;
            public double TargetX, TargetY;
            public double Age, Duration;
            public int ColorIndex;
        }

        public FireworkSurface(FireworkAudio audio)
        {
            this.audio = audio;

            brushes = new SolidColorBrush[colors.Length];
            glows = new RadialGradientBrush[colors.Length];
            trailPens = new Pen[colors.Length];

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
            if (time >= nextLaunch && time < 3.0)
            {
                LaunchRocket();

                nextLaunch = time + 0.25
                    + random.NextDouble() * 0.35;
            }

            // Движение ракет.
            for (int i = rockets.Count - 1; i >= 0; i--)
            {
                Rocket r = rockets[i];

                r.Age += dt;

                if (r.Age >= r.Duration)
                {
                    Explode(r.TargetX, r.TargetY, r.ColorIndex);
                    rockets.RemoveAt(i);
                }
            }

            // Физика частиц после взрыва.
            double drag = Math.Exp(-0.9 * dt);

            for (int i = particles.Count - 1; i >= 0; i--)
            {
                Particle p = particles[i];

                p.Life -= dt;

                if (p.Life <= 0)
                {
                    particles.RemoveAt(i);
                    continue;
                }

                p.VX *= drag;
                p.VY *= drag;

                // Гравитация.
                p.VY += 110 * Scale * dt;

                p.X += p.VX * dt;
                p.Y += p.VY * dt;
            }

            InvalidateVisual();
        }

        private void LaunchRocket()
        {
            audio.PlayLaunch();
            rockets.Add(new Rocket
            {
                StartX = ActualWidth *
                    (0.1 + random.NextDouble() * 0.8),

                StartY = ActualHeight + 15,

                TargetX = ActualWidth *
                    (0.15 + random.NextDouble() * 0.7),

                TargetY = ActualHeight *
                    (0.12 + random.NextDouble() * 0.43),

                Duration = 0.55 + random.NextDouble() * 0.35,

                ColorIndex = random.Next(colors.Length)
            });
        }

        private void Explode(double x, double y, int colorIndex)
        {
            audio.PlayExplosion();
            int count = random.Next(180, 280);

            double power = (250 + random.NextDouble() * 250)
                * Scale;

            for (int i = 0; i < count; i++)
            {
                double angle = random.NextDouble() * Math.PI * 2;

                double speed = power *
                    (0.25 + random.NextDouble() * 0.75);

                double life = 1.0
                    + random.NextDouble() * 1.5;

                int c = random.NextDouble() < 0.85
                    ? colorIndex
                    : random.Next(colors.Length);

                particles.Add(new Particle
                {
                    X = x,
                    Y = y,

                    VX = Math.Cos(angle) * speed,
                    VY = Math.Sin(angle) * speed,

                    Life = life,
                    MaxLife = life,

                    Size = (1.2 + random.NextDouble() * 1.6)
                        * Scale,

                    ColorIndex = c
                });
            }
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

                Point tail = new Point(
                    p.X - p.VX * 0.13,
                    p.Y - p.VY * 0.13);

                dc.PushOpacity(alpha);

                dc.DrawLine(
                    trailPens[p.ColorIndex], tail, head);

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
