using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Media;

namespace NewYearFireworks
{
    // All methods must be called on the WPF UI thread.
    public sealed class FireworkAudio : IDisposable
    {
        private readonly List<Voice> launches = new List<Voice>();
        private readonly List<Voice> bursts = new List<Voice>();
        private readonly Random random = new Random();
        private string tempDir;
        private bool disposed;

        public FireworkAudio(double launchVolume = 0.35, double burstVolume = 0.75)
        {
            try
            {
                tempDir = Path.Combine(Path.GetTempPath(),
                    "NewYearFireworks-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                AddVoice(launches, "launch1.wav", launchVolume, 0.60);
                AddVoice(launches, "launch2.wav", launchVolume, 0.60);
                AddVoice(bursts, "burst1.wav", burstVolume, 1.45);
                AddVoice(bursts, "burst2.wav", burstVolume, 1.53);
                AddVoice(bursts, "burst3.wav", burstVolume, 1.61);
                AddVoice(bursts, "burst4.wav", burstVolume, 1.69);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Firework audio: " + ex.Message);
            }
        }

        private void AddVoice(List<Voice> group, string name, double volume, double duration)
        {
            if (volume <= 0) return;
            try
            {
                Assembly assembly = typeof(FireworkAudio).Assembly;
                string resource = Array.Find(assembly.GetManifestResourceNames(),
                    n => n.EndsWith("." + name, StringComparison.OrdinalIgnoreCase));
                if (resource == null)
                    throw new FileNotFoundException("Embedded resource not found: " + name);

                string path = Path.Combine(tempDir, name);
                using (Stream input = assembly.GetManifestResourceStream(resource))
                using (FileStream output = File.Create(path))
                    input.CopyTo(output);

                Voice voice = new Voice(volume, duration);
                group.Add(voice);
                voice.Open(path);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Firework audio: " + ex.Message);
            }
        }

        public void PlayLaunch() { Play(launches); }
        public void PlayExplosion() { Play(bursts); }

        private void Play(List<Voice> group)
        {
            if (disposed) return;
            DateTime now = DateTime.UtcNow;
            List<Voice> free = group.FindAll(v => !v.Failed && v.BusyUntil <= now);
            Voice voice = null;
            if (free.Count > 0)
                voice = free[random.Next(free.Count)];
            else
            {
                // If every channel is busy, omit this sound instead of cutting a tail.
                return;
            }
            voice.Play(0.85 + random.NextDouble() * 0.15);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (Voice voice in launches) voice.Close();
            foreach (Voice voice in bursts) voice.Close();
            launches.Clear();
            bursts.Clear();
            try
            {
                if (tempDir != null && Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Audio cleanup: " + ex.Message);
            }
        }

        private sealed class Voice
        {
            private readonly MediaPlayer player = new MediaPlayer();
            private readonly double volume, duration;
            private bool ready, closed;
            private DateTime pending = DateTime.MinValue;
            private double pendingGain;
            public bool Failed { get; private set; }
            public DateTime BusyUntil { get; private set; }

            public Voice(double volume, double duration)
            {
                this.volume = volume;
                this.duration = duration;
                player.MediaOpened += (s, e) =>
                {
                    if (closed) return;
                    ready = true;
                    if ((DateTime.UtcNow - pending).TotalMilliseconds <= 250)
                        Start(pendingGain);
                    pending = DateTime.MinValue;
                };
                player.MediaFailed += (s, e) =>
                {
                    Failed = true;
                    System.Diagnostics.Debug.WriteLine("Firework audio: " + e.ErrorException);
                };
            }

            public void Open(string path)
            {
                try { player.Open(new Uri(path, UriKind.Absolute)); }
                catch (Exception ex)
                {
                    Failed = true;
                    System.Diagnostics.Debug.WriteLine(ex.Message);
                }
            }

            public void Play(double gain)
            {
                if (closed || Failed) return;
                BusyUntil = DateTime.UtcNow.AddSeconds(duration + 0.03);
                if (ready) Start(gain);
                else { pending = DateTime.UtcNow; pendingGain = gain; }
            }

            private void Start(double gain)
            {
                try
                {
                    player.Stop();
                    player.Position = TimeSpan.Zero;
                    player.Volume = volume * gain;
                    player.Play();
                }
                catch (Exception ex)
                {
                    Failed = true;
                    System.Diagnostics.Debug.WriteLine(ex.Message);
                }
            }

            public void Close()
            {
                closed = true;
                try { player.Close(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            }
        }
    }
}
