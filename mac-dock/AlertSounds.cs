// Alert tones in the manner of macOS and iOS, synthesized here (no Apple audio is shipped): a radar-like pulse for
// timers and alarms, a glassy ping for reminders and events. Setting (dock.txt): island-mac-sounds, on by default.

using System;
using System.IO;
using System.Media;
using System.Text;

namespace MacDock
{
    static class AlertSounds
    {
        const int Rate = 44100;
        static SoundPlayer timer, reminder;

        public static void Timer() { Play(ref timer, false); }
        public static void Reminder() { Play(ref reminder, true); }

        static void Play(ref SoundPlayer player, bool ping)
        {
            try
            {
                if (!SetCfg.GetBool("island-mac-sounds", true)) return;
                if (player == null) { player = new SoundPlayer(Wave(ping ? Ping() : Radar())); player.Load(); }
                player.Stream.Position = 0;
                player.Play(); // returns immediately
            }
            catch (Exception e) { Program.Log(e); }
        }

        // Three sweeps of quick rising pulses, each pulse a bright marimba-like blip.
        static double[] Radar()
        {
            var s = new double[(int)(Rate * 2.4)];
            double[] notes = { 1175, 1397, 1568, 1760, 2093 };
            for (int sweep = 0; sweep < 3; sweep++)
                for (int i = 0; i < notes.Length; i++)
                    Strike(s, sweep * 0.72 + i * 0.075, notes[i], 0.26 + 0.03 * i, 22, new[] { 1.0, 3.9 }, new[] { 1.0, 0.18 });
            return s;
        }

        // One struck glass: inharmonic partials, the high ones dying first.
        static double[] Ping()
        {
            var s = new double[(int)(Rate * 1.3)];
            Strike(s, 0, 1480, 0.5, 4.2, new[] { 1.0, 2.0, 2.76, 5.4 }, new[] { 1.0, 0.22, 0.3, 0.1 });
            return s;
        }

        static void Strike(double[] s, double from, double hz, double level, double decay, double[] ratio, double[] mix)
        {
            for (int i = (int)(from * Rate); i < s.Length; i++)
            {
                double t = i / (double)Rate - from, attack = Math.Min(1, t / 0.003), tail = Math.Min(1, (s.Length - i) / (Rate * 0.02));
                for (int k = 0; k < ratio.Length; k++)
                    s[i] += level * mix[k] * attack * tail * Math.Exp(-decay * (1 + k * 0.7) * t) * Math.Sin(2 * Math.PI * hz * ratio[k] * t);
            }
        }

        // 16-bit mono.
        static MemoryStream Wave(double[] s)
        {
            var m = new MemoryStream();
            var w = new BinaryWriter(m, Encoding.ASCII);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + s.Length * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(s.Length * 2);
            foreach (double v in s) w.Write((short)(Math.Max(-1, Math.Min(1, v * 0.5)) * 32000));
            w.Flush();
            m.Position = 0;
            return m;
        }
    }
}
