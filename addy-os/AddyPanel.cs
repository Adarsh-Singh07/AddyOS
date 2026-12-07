// Addy growing out of the island, after the iOS 27 motion: a round glass drop with a streak of light while it
// listens, a dark pill with a ring of dots while it thinks, a wide dark panel for the answer, then back into the island.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace AddyOS
{
    sealed partial class DockForm
    {
        // Addy's suggestions: apps that are running, then pinned ones, with their icons as the dock shows them.
        internal List<Item> AddySuggestions(int count)
        {
            return items.Where(i => i.Kind == Kind.App && i.Icon != null && !string.IsNullOrEmpty(i.Label)).OrderBy(i => i.Handles.Count > 0 ? 0 : 1).Take(count).ToList();
        }
        internal void AddyActivate(Item it) { BeginInvoke((Action)(() => Activate(it))); }
    }

    sealed partial class IslandForm
    {
        internal sealed partial class AddyView : SheetView
        {
            public override string Title { get { return AddyMemory.AssistantName; } }
            public override string Symbol { get { return null; } }
            public override Color Tint { get { return Color.FromArgb(160, 110, 255); } }
            public override bool Free { get { return true; } }
            public override bool StaysOpen { get { return !closed && (AddyLive.IsActive || thinking || listening || streaming || AddyLive.CurrentState == AddyLiveState.Error || clock.Elapsed.TotalSeconds < 2.0); } }
            // Frames at the display's rate while anything moves; a calm orb afterwards is a still picture.
            public override int RefreshMs { get { return 250; } }
            public override bool Animating { get { return moving || !closed && (following || listening || thinking || streaming || AddyLive.IsActive || clock.Elapsed.TotalSeconds < Math.Max(6, until)); } }

            const double LeastThought = 0.75; // the thinking pill is seen even when the answer is instant

            readonly LineInput input = new LineInput(300);
            readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            readonly Font answerFont = Typography.Text(11.5f, Weight.Regular);
            readonly Font askFont = Typography.Text(13.5f, Weight.Regular);
            sealed class Suggestion { public Item App; public string Name; public Bitmap Picture; }
            readonly List<Suggestion> apps = new List<Suggestion>(); // copies: the dock may rebuild its icons while Addy is open
            float readyW = 1;
            Spring deepness;
            bool deepPlaced;

            Action<AddyLiveState, string> onLiveState;
            Action<string> onUserTrans, onModelTrans;
            Action onTurnDone, onDismissReq;
            Action<float> onLiveLevel;
            bool liveHooked;
            bool showHistory;
            bool newUserTurnPending = true, newModelTurnPending = true, savedCurrentTurn;
            string rollingCaption = "";

            static string TailCaption(string text, int maxChars)
            {
                string s = RegexWhitespace(text);
                if (s.Length <= maxChars) return s;
                int start = s.Length - maxChars;
                int space = s.IndexOf(' ', start);
                if (space > start && space < s.Length - 12) start = space + 1;
                return "\u2026" + s.Substring(start).TrimStart();
            }

            static string RegexWhitespace(string text)
            {
                if (string.IsNullOrEmpty(text)) return "";
                return System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s+", " ");
            }

            public override void Opened()
            {
                SearchOpened();
                HookLive();
                DockForm dock = DockForm.Instance;
                if (dock == null) return;
                try
                {
                    int px = (int)Math.Ceiling(60 * S.Ds * IslandCfg.Scale);
                    foreach (Item i in dock.AddySuggestions(4))
                    {
                        var picture = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                        using (Graphics g = Graphics.FromImage(picture)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(IconGlass.Of(i.Icon), 0, 0, px, px); }
                        apps.Add(new Suggestion { App = i, Name = i.Label, Picture = picture });
                    }
                }
                catch (Exception e) { Program.Log("Addy suggestions: " + e.Message); }
            }

            void HookLive()
            {
                if (liveHooked) return;
                liveHooked = true;
                onLiveState = (st, msg) => Post(() =>
                {
                    liveMsg = msg ?? "";
                    if (st == AddyLiveState.Connecting || st == AddyLiveState.Thinking) { thinking = true; listening = false; streaming = false; askedAt = clock.Elapsed.TotalSeconds; }
                    else if (st == AddyLiveState.Listening) { listening = true; thinking = false; }
                    else if (st == AddyLiveState.Speaking) { listening = false; thinking = false; streaming = true; byModel = true; }
                    else if (st == AddyLiveState.Error) { listening = false; thinking = false; streaming = false; answer = msg ?? "Connection error."; rollingCaption = TailCaption(answer, 72); flash = 1; until = clock.Elapsed.TotalSeconds + 15; }
                    else if (st == AddyLiveState.Idle) { listening = false; thinking = false; streaming = false; }
                    S.Changed();
                });
                onUserTrans = txt => Post(() =>
                {
                    if (newUserTurnPending)
                    {
                        if (!savedCurrentTurn && asked.Length > 0 && answer.Length > 0) AddyTalk.Add(asked, answer);
                        asked = "";
                        answer = "";
                        rollingCaption = "";
                        streaming = false;
                        savedCurrentTurn = false;
                        newUserTurnPending = false;
                        newModelTurnPending = true;
                    }
                    asked = (asked + txt).TrimStart();
                    rollingCaption = TailCaption(asked, 72);
                    toEnd = true;
                    S.Changed();
                });
                onModelTrans = txt => Post(() =>
                {
                    if (newModelTurnPending)
                    {
                        answer = "";
                        rollingCaption = "";
                        savedCurrentTurn = false;
                        newModelTurnPending = false;
                    }
                    if (thinking) flash = 1;
                    thinking = false; listening = false; streaming = true; byModel = true;
                    answer = (answer + txt).TrimStart();
                    rollingCaption = TailCaption(answer, 72);
                    toEnd = true;
                    S.Changed();
                });
                onTurnDone = () => Post(() =>
                {
                    streaming = false;
                    if (!savedCurrentTurn && asked.Length > 0 && answer.Length > 0)
                    {
                        AddyTalk.Add(asked, answer);
                        savedCurrentTurn = true;
                    }
                    newUserTurnPending = true;
                    newModelTurnPending = true;
                    until = clock.Elapsed.TotalSeconds + 3;
                    S.Changed();
                });
                onLiveLevel = lv =>
                {
                    level = Math.Max(0f, Math.Min(1f, lv));
                };
                onDismissReq = () => Post(() =>
                {
                    if (!closed) S.Dismiss(false);
                });
                AddyLive.StateChanged += onLiveState;
                AddyLive.UserTranscript += onUserTrans;
                AddyLive.ModelTranscript += onModelTrans;
                AddyLive.TurnCompleted += onTurnDone;
                AddyLive.LevelUpdated += onLiveLevel;
                AddyLive.DismissRequested += onDismissReq;
            }

            public void BeginLiveVoice()
            {
                HookLive();
                turn++;
                showHistory = false;
                newUserTurnPending = true;
                newModelTurnPending = true;
                savedCurrentTurn = false;
                rollingCaption = "";
                asked = ""; answer = ""; pending = null; searched = ""; input.Clear();
                thinking = true; listening = false; streaming = false;
                askedAt = clock.Elapsed.TotalSeconds;
                AddyLive.StartSession(true);
                S.Changed();
            }

            string asked = "", answer = "", pending, liveMsg = "";
            bool listening, thinking, streaming, closed, moving = true, placed;
            float level, amp, thinkW, replyW, flash;
            double until, drawn, askedAt;  // motion runs on until "until"; the time of the last frame
            int frames, turn, drawCount;
            double spent;                  // for the log: time spent in consecutive frames
            // the drop's size and its corner radii, the island's width, the typing field
            Spring wide, high, round, upper, lower, cap, field;
            RectangleF island, drop, entry;

            public override void Closed()
            {
                closed = true; flash = 1;
                if (liveHooked)
                {
                    AddyLive.StateChanged -= onLiveState;
                    AddyLive.UserTranscript -= onUserTrans;
                    AddyLive.ModelTranscript -= onModelTrans;
                    AddyLive.TurnCompleted -= onTurnDone;
                    AddyLive.LevelUpdated -= onLiveLevel;
                    AddyLive.DismissRequested -= onDismissReq;
                    liveHooked = false;
                }
                if (AddyLive.IsActive) AddyLive.StopSession(true);
                AddyWake.MarkClosed();
                StopVoice(); SearchClosed();
                foreach (var a in apps) a.Picture.Dispose();
                apps.Clear();
                if (layer != null) { layer.Dispose(); layer = null; }
                if (frames > 30) Program.Log("Addy frames: " + frames + ", average " + (spent * 1000 / frames).ToString("0.0") + " ms apart");
            }

            public override void Typed(char ch) { StopVoice(); input.Type(ch); QueryChanged(); S.Changed(); }

            public override bool Key(Keys key)
            {
                if (key == Keys.Escape)
                {
                    if (AddyLive.IsActive) AddyLive.StopSession(true);
                    S.Dismiss(false);
                    return true;
                }
                if (ResultKey(key)) return true;
                if (key == Keys.Enter) { Submit(input.Text); return true; }
                if (!input.Key(key)) return false;
                StopVoice(); QueryChanged();
                S.Changed();
                return true;
            }

            void Post(Action a)
            {
                try { if (!S.IsDisposed) S.BeginInvoke((Action)(() => { if (!closed && !S.IsDisposed) { a(); S.Changed(); } })); }
                catch (InvalidOperationException) { }
            }

            public void Submit(string text)
            {
                if (text == "~listen" || text == "~think") { listening = text == "~listen"; thinking = !listening; level = 0.7f; askedAt = double.MaxValue; S.Changed(); return; }
                StopVoice();
                if (text.StartsWith("?") && text.Length > 1) { input.Clear(); input.Insert(text.Substring(1)); QueryChanged(); FindFiles(); S.Changed(); return; }
                text = (text ?? "").Trim();
                spoken = false;
                // a goodbye ends the conversation
                if (AddyTalk.Turns.Count > 0 && System.Text.RegularExpressions.Regex.IsMatch(text, @"^(ok(ay)?,? )?(thanks|thank you|that's all|that is all|bye|goodbye|stop|never ?mind)( addy)?[.!]?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                { AddyTalk.Clear(); S.Dismiss(false); return; }
                IslandForm f = sheetOwner;
                if (text.Length == 0 || f == null) return;
                int mine = ++turn;
                byModel = false; searched = ""; asked = text; answer = ""; rollingCaption = ""; newUserTurnPending = false; newModelTurnPending = true; savedCurrentTurn = false; pending = null; thinking = true; streaming = false; askedAt = clock.Elapsed.TotalSeconds; input.Clear(); S.ScrollTop();
                try
                {
                    f.AddyRun(text,
                        reply =>
                        {
                            Action show = () =>
                            {
                                if (mine != turn || reply == null) return; // null: still thinking
                                if (streaming) { streaming = false; answer = reply; Finished(); }
                                else pending = reply;
                            };
                            if (S.InvokeRequired) Post(show); else show();
                        },
                        action => Post(() => { if (mine == turn) S.CloseThen(action); }),
                        part => Post(() =>
                        {
                            if (mine != turn) return;
                            bool first = !streaming;
                            if (thinking) flash = 1;
                            thinking = false; streaming = true; byModel = true; answer = part;
                            if (first && spoken && AddyTalk.On && !following) FollowUp(); // the microphone is open while it writes
                        }),
                        () => closed || mine != turn);
                }
                catch (Exception ex) { Program.Log("Addy: " + ex); pending = "Something went wrong."; }
                S.Changed();
            }

            void Listen()
            {
                if (AddyLive.IsActive)
                {
                    if (AddyLive.PushToTalk) { AddyLive.SetPttHeld(true); }
                    else { AddyLive.MicMuted = !AddyLive.MicMuted; }
                    S.Changed();
                    return;
                }
                BeginLiveVoice();
            }

            void StopVoice()
            {
                listening = following = false;
            }

            public override bool Contains(Point p) { return island.Contains(p) || drop.Contains(p) || entry.Contains(p); }

            // Clear glass: the drawing's own transparency, no blur behind.
            public override void Glass(Control host, Surface surface, float us) { surface.GlassBase = 0; LiveBlur.Set(host); }

            static float Toward(float now, float want, double dt, double rate) { return now + (want - now) * (float)(1 - Math.Exp(-rate * dt)); }
            static float Unit(float v) { return Math.Max(0, Math.Min(1, v)); }

            // A rounded shape whose top and bottom corners may differ: rx across, "top" and "bottom" down.
            static GraphicsPath Shape(RectangleF r, float rx, float top, float bottom)
            {
                rx = Math.Max(0.5f, Math.Min(rx, r.Width / 2));
                float fit = Math.Min(1, r.Height / Math.Max(1, top + bottom));
                top = Math.Max(0.5f, top * fit); bottom = Math.Max(0.5f, bottom * fit);
                var p = new GraphicsPath();
                p.AddArc(r.Left, r.Top, rx * 2, top * 2, 180, 90);
                p.AddArc(r.Right - rx * 2, r.Top, rx * 2, top * 2, 270, 90);
                p.AddArc(r.Right - rx * 2, r.Bottom - bottom * 2, rx * 2, bottom * 2, 0, 90);
                p.AddArc(r.Left, r.Bottom - bottom * 2, rx * 2, bottom * 2, 90, 90);
                p.CloseFigure();
                return p;
            }

            static void Gradient(Graphics g, GraphicsPath path, RectangleF r, Color[] colors, float[] at, Pen pen)
            {
                using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.Black, Color.Black, 90f))
                {
                    b.InterpolationColors = new ColorBlend { Colors = colors, Positions = at };
                    if (pen == null) g.FillPath(b, path);
                    else { pen.Brush = b; g.DrawPath(pen, path); }
                }
            }

            // The glass rim of the growing field. A rim is computed per size (~2 ms each), so while the field grows towards
            // its resting size the four corners are cut from that one rim instead.
            bool FieldRim(Graphics g, RectangleF r, float radius, float opacity, float s)
            {
                float w = layerWide, h = 130 * s;
                if (w <= 0 || r.Width > w + 0.5f || r.Height > h + 0.5f || radius < 40 * s - 0.1f || !GlassRim.On) return GlassRim.Around(g, r, radius, opacity, s);
                float mx = r.Left + r.Width / 2, my = r.Top + r.Height / 2;
                for (int i = 0; i < 4; i++)
                {
                    bool right = (i & 1) != 0, low = (i & 2) != 0;
                    var state = g.Save();
                    g.SetClip(RectangleF.FromLTRB(right ? mx : r.Left - 2, low ? my : r.Top - 2, right ? r.Right + 2 : mx, low ? r.Bottom + 2 : my), CombineMode.Intersect);
                    GlassRim.Around(g, new RectangleF(right ? r.Right - w : r.Left, low ? r.Bottom - h : r.Top, w, h), radius, opacity, s);
                    g.Restore(state);
                }
                return true;
            }

            static void Glow(Graphics g, float x, float y, float w, float h, Color c)
            {
                if (c.A == 0 || w < 2 || h < 2) return;
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(x - w / 2, y - h / 2, w, h);
                    using (var b = new PathGradientBrush(path) { CenterPoint = new PointF(x, y), CenterColor = c, SurroundColors = new[] { Color.FromArgb(0, c) } })
                        g.FillPath(b, path);
                }
            }

            public override void Draw(Graphics g, RectangleF area, int unused)
            {
                float s = S.Ds;
                // the resting island's own centre on the screen, to the pixel
                Rectangle screen = TopBar.BarScreen().Bounds;
                float us = IslandCfg.Scale, home = screen.Left + (screen.Width - (int)Math.Ceiling(CanvasW * us)) / 2 + ((CanvasW - IdleW) / 2 + IdleW / 2f) * us;
                float cx = (home - S.Left) / us;
                double t = clock.Elapsed.TotalSeconds, gap = t - drawn, dt = Math.Max(0.001, Math.Min(drawCount++ < 3 || gap > 0.1 ? 1.0 / 120 : 0.025, gap)); // a slow first frame or hitch never jumps the springs ahead
                drawn = t;
                if (gap > 0 && gap < 0.06) { frames++; spent += gap; }
                float idle = S.IdleSize.Width, ih = S.IdleSize.Height;
                // exactly where the resting island sits in the menu bar, so nothing of it shows around Addy
                float top = (float)(Math.Round(Math.Max(0, (TopBar.BarHeight - 1 - IdleH * IslandCfg.Scale) / 2.0)) / IslandCfg.Scale);
                if (!placed)
                {
                    placed = true;
                    wide = new Spring(idle); high = new Spring(ih); round = new Spring(ih / 2); upper = new Spring(ih / 2); lower = new Spring(ih / 2); cap = new Spring(idle); field = new Spring(0);
                }
                if (pending != null && thinking && t - askedAt >= LeastThought) { answer = pending; pending = null; thinking = false; flash = 1; until = t + 2; Finished(); }

                bool isErrState = AddyLive.CurrentState == AddyLiveState.Error && !string.IsNullOrEmpty(answer);
                bool compactLive = AddyLive.IsActive && !showHistory && !isErrState;
                bool keep = !compactLive && (thinking || (listening && asked.Length > 0 && answer.Length == 0)) && (AddyTalk.On && AddyTalk.Turns.Count > 0 || AddyLive.IsActive && asked.Length > 0);
                bool reply = isErrState || (!compactLive && ((!listening && (keep || !thinking && answer.Length > 0)) || (AddyLive.IsActive && showHistory && (asked.Length > 0 || answer.Length > 0))));
                bool ready = !listening && !thinking && !reply && !AddyLive.IsActive; // "Search or Ask", with apps under it
                readyW = Toward(readyW, ready ? 1 : 0, dt, 14);
                amp = Toward(amp, listening || following || AddyLive.IsActive ? 0.25f + 0.75f * level : 0.12f, dt, 12);
                thinkW = Toward(thinkW, (thinking || (AddyLive.IsActive && AddyLive.CurrentState == AddyLiveState.Connecting)) && !keep && !reply ? 1 : 0, dt, 13);
                replyW = Toward(replyW, reply ? 1 : 0, dt, 11);
                flash = Toward(flash, 0, dt, closed ? 7 : 2.6);

                // the shape wanted now
                string body = reply && !keep ? Typography.Safe(answer) : "";
                Font font = reply ? Typography.FontFor(answerFont, body) : answerFont;
                bool weather = reply && !keep && WeatherFeed.Data != null && (asked.IndexOf("weather", StringComparison.OrdinalIgnoreCase) >= 0 || asked.IndexOf("temperature", StringComparison.OrdinalIgnoreCase) >= 0);
                float panelW = 400 * s, textW = panelW - 68 * s, most = area.Height - 62 * s;
                List<AddyTurn> before = reply ? Earlier() : new List<AddyTurn>();
                float past = Thread(g, before, 0, 0, textW, 0, false);
                bool offer = reply && answer == AddyNoProvider;
                bool isErrBanner = reply && !offer && AddyLive.CurrentState == AddyLiveState.Error;
                string[] chips = reply && !keep && !streaming && !offer && !isErrBanner && AddyTalk.On ? Chips() : new string[0];
                float more = offer || isErrBanner || chips.Length > 0 ? 44 * s : 0;
                float tall = keep ? 26 * s : reply ? g.MeasureString(body, font, (int)textW).Height + 4 : 0, textTop = Math.Max(ih + (AddyLive.IsActive || isErrBanner ? 28 * s : 12 * s), AddyLive.IsActive || isErrBanner ? 48 * s : 24 * s), card = weather ? 104 * s : 0;
                bool liveBadge = AddyLive.IsActive || AddyLive.CurrentState == AddyLiveState.Error;
                bool showWaveBars = AddyLive.IsActive && !reply && (AddyLive.CurrentState == AddyLiveState.Listening || AddyLive.CurrentState == AddyLiveState.Speaking || listening);
                string liveCaption = compactLive ? Typography.Safe((rollingCaption ?? "").Trim()) : "";
                bool hasCaption = liveCaption.Length > 0;
                float wantW, wantH, rx, rt, rb;
                if (ready) { wantW = 396 * s; wantH = 98 * s; rx = rt = rb = 46 * s; }
                else if (reply) { wantW = panelW; wantH = Math.Min(most, textTop + past + tall + more + (card > 0 ? card + 26 * s : textTop)); rx = rt = rb = 38 * s; }
                else if (compactLive || (thinking && !keep))
                {
                    wantW = liveBadge ? 344 * s : 232 * s;
                    wantH = showWaveBars ? (hasCaption ? 124 * s : 108 * s) : (liveBadge ? 94 * s : 88 * s);
                    rx = 34 * s; rt = rb = 32 * s;
                }
                else
                {
                    float swell = listening ? amp : 0;
                    wantW = (liveBadge ? 344 : 232) * s * (1 + 0.02f * swell); wantH = (showWaveBars ? (hasCaption ? 124 : 108) : 94) * s * (1 + 0.03f * swell);
                    rx = rt = rb = wantH / 2;
                }
                // never narrower than an island that is showing media or the time
                if (!closed && idle + 28 * s > wantW) { wantW = idle + 28 * s; if (listening || !reply && !thinking) rx = rt = rb = wantH / 2; }
                if (closed) { wantW = idle; wantH = ih; rx = rt = rb = ih / 2; } // lands on the island
                double stiff = closed ? 34 : 24;
                wide.Step(wantW, stiff, 1.0, dt); high.Step(wantH, stiff, 1.0, dt); // critically damped: no bounce
                round.Step(rx, stiff, 1.0, dt); upper.Step(rt, stiff, 1.0, dt); lower.Step(rb, stiff, 1.0, dt);
                cap.Step(closed ? idle : Math.Max(idle, 104 * s), 28, 1.0, dt);
                bool find = Searching;
                field.Step(!closed && (reply || find || ready && apps.Count > 0 && t > 0.06) ? 1 : 0, 24, 1.0, dt);
                float wantDeep = find ? Math.Min(ResultsHeight(s), area.Height - 90 * s - 22 * s) : 130 * s;
                if (ready && !closed) layerWide = wantW;
                if (!deepPlaced) { deepPlaced = true; deepness = new Spring(130 * s); }
                deepness.Step(wantDeep, 19, 1.0, dt);
                moving = !deepness.IsSettled(wantDeep, 0.5) || !wide.IsSettled(wantW, 0.4) || !high.IsSettled(wantH, 0.4) || flash > 0.02f || Math.Abs(thinkW - (thinking && !keep ? 1 : 0)) > 0.01f || Math.Abs(replyW - (reply ? 1 : 0)) > 0.01f;

                island = new RectangleF(cx - (float)cap.Value / 2, top, (float)cap.Value, ih);
                drop = new RectangleF(cx - (float)wide.Value / 2, top, (float)wide.Value, (float)high.Value);
                float shownField = Unit((float)field.Value);
                float under = drop.Width * (0.6f + 0.4f * shownField), deep = reply ? 40 * s : (float)deepness.Value * (0.5f + 0.5f * shownField);
                entry = shownField > 0.02f ? new RectangleF(cx - under / 2, drop.Bottom + (reply ? 8 : 11) * s - (1 - shownField) * 30 * s, under, deep) : RectangleF.Empty;
                float grown = Unit((drop.Height - ih) / (40 * s));
                float orbW = Unit(1 - thinkW - replyW - readyW);

                // the typing field, under the drop
                if (!entry.IsEmpty)
                    using (var path = Layered.RoundedRect(entry, reply ? entry.Height / 2 - 0.5f : Math.Min(40 * s, entry.Height / 2 - 0.5f)))
                    using (var fill = new SolidBrush(Color.FromArgb((int)(240 * shownField), 6, 6, 9)))
                    using (var rim = new Pen(Color.FromArgb((int)(48 * shownField), 255, 255, 255), s))
                    { g.FillPath(fill, path); if (!FieldRim(g, entry, reply ? entry.Height / 2 : Math.Min(40 * s, entry.Height / 2), (float)shownField, s)) g.DrawPath(rim, path); }

                // a faint light spilling under the glass
                Glow(g, cx, drop.Bottom, drop.Width * 0.9f, 34 * s, Color.FromArgb((int)(34 * orbW * grown), 190, 200, 235));

                using (var path = Shape(drop, (float)round.Value, (float)upper.Value, (float)lower.Value))
                {
                    // black where it leaves the island; clear glass in the lower half while it is a drop
                    int clear = (int)(250 - 178 * orbW * grown), mid = (int)(252 - 40 * orbW * grown);
                    Gradient(g, path, drop, new[] { Color.Black, Color.FromArgb(mid, 0, 0, 0), Color.FromArgb(clear, 8, 8, 12), Color.FromArgb(clear, 62, 62, 74) }, new[] { 0f, 0.5f, 0.78f, 1f }, null);
                    var inside = g.Save();
                    g.SetClip(path, CombineMode.Intersect);

                    // Upper orb / wave lane strictly below the top notch and above the status badge.
                    float orbBandTop = drop.Top + Math.Max(ih + 4 * s, 26 * s);
                    float orbBandH = ready ? drop.Height - (orbBandTop - drop.Top) : 28 * s;
                    float mid0 = orbBandTop + orbBandH * 0.5f;
                    float gather = 1 - thinkW, light = grown * Unit(1 - replyW * 2) * Unit(1.4f - thinkW * 1.8f);
                    float waveWide = drop.Width * 0.86f * Math.Max(0.2f, gather);
                    AddyLight.Wave(g, new RectangleF(cx - waveWide / 2, orbBandTop, waveWide, orbBandH), t, amp, light * Unit(orbW + thinkW * 0.8f * (1 - readyW)));

                    if (thinkW > 0.02f && replyW < 0.3f && !closed)
                        AddyLight.Dots(g, cx, mid0, 9.5f * s, t, Unit(thinkW)); // dedicated upper band, never overlaps status text below

                    if (reply)
                    {
                        // words and card appear once the panel has room for them
                        float have = Unit((drop.Width - 270 * s) / (panelW - 270 * s));
                        int a = (int)(255 * have * have);
                        float x = cx - textW / 2, y = drop.Top + textTop;
                        // one scrolling column: the earlier turns, this answer, its card
                        float content = past + tall + more + (card > 0 ? card + 14 * s : 0), foot = card > 0 ? 14 * s : textTop;
                        float room = Math.Max(1, drop.Height - textTop - foot), full = most - textTop - foot;
                        S.ScrollLimit(content - full);
                        if (toEnd || streaming) { toEnd = false; S.ScrollTo(content - full); }
                        var cut = g.Save();
                        g.SetClip(new RectangleF(drop.Left, y, drop.Width, room), CombineMode.Intersect);
                        float at0 = y - S.Scroll;
                        Thread(g, before, x, at0, textW, a, true);
                        using (var b = new SolidBrush(S.White(a)))
                        using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                            g.DrawStringAA(body, font, b, new RectangleF(x, at0 + past, textW, tall), sf);
                        if (card > 0) WeatherCard(g, new RectangleF(drop.Left + 14 * s, at0 + past + tall + 14 * s, drop.Width - 28 * s, card), a);
                        if (keep)
                            for (int i = 0; i < 3; i++)
                            {
                                float pulse = (float)(0.5 + 0.5 * Math.Sin(t * 7 - i * 0.9));
                                S.Dot(g, Color.FromArgb((int)(a * (0.3f + 0.7f * pulse)), 255, 255, 255), cx + (i - 1) * 14 * s, at0 + past + 12 * s, (6 + 2 * pulse) * s);
                            }
                        if (chips.Length > 0 && a > 40)
                        {
                            float cw = 124 * s, from = cx - (chips.Length * (cw + 8 * s) - 8 * s) / 2;
                            for (int i = 0; i < chips.Length; i++)
                            {
                                string ask = chips[i];
                                S.Button(g, new RectangleF(from + i * (cw + 8 * s), at0 + past + tall + (card > 0 ? card + 22 * s : 10 * s), cw, 28 * s), ask, Color.FromArgb(120, 180, 255), a, () => Submit(ask == "Shorter" ? "say that again in one short sentence" : ask));
                            }
                        }
                        if (copied != null && t < copiedUntil)
                            S.Say(g, "Copied", S.Small, S.White(a), new RectangleF(cx - 40 * s, drop.Top + 4 * s + S.IdleSize.Height, 80 * s, 16 * s), StringAlignment.Center);
                        if (offer && a > 40)
                        {
                            S.Button(g, new RectangleF(cx - 170 * s, at0 + past + tall + 10 * s, 176 * s, 30 * s), "Add Gemini API Key\u2026", Color.FromArgb(120, 180, 255), a, () => S.CloseThen(() => SettingsForm.ShowSettings("island-addy")));
                            S.Button(g, new RectangleF(cx + 14 * s, at0 + past + tall + 10 * s, 156 * s, 30 * s), "Get Free Key \u2197", Color.FromArgb(48, 209, 88), a, () => { try { System.Diagnostics.Process.Start("https://aistudio.google.com/apikey"); } catch { } });
                        }
                        if (isErrBanner && a > 40)
                        {
                            S.Button(g, new RectangleF(cx - 154 * s, at0 + past + tall + 10 * s, 128 * s, 30 * s), "Retry Live", Color.FromArgb(48, 209, 88), a, () => BeginLiveVoice());
                            S.Button(g, new RectangleF(cx - 14 * s, at0 + past + tall + 10 * s, 168 * s, 30 * s), AddyMemory.AssistantName + " Settings\u2026", Color.FromArgb(120, 180, 255), a, () => S.CloseThen(() => SettingsForm.ShowSettings("island-addy")));
                        }
                        g.Restore(cut);
                    }

                    // Status indicator badge + Live Voice Waveform.
                    if (!closed && grown > 0.35f)
                    {
                        string stText = isErrBanner ? "Gemini Live Unavailable" : AddyLive.StateLabel();
                        Color dotC = AddyLive.CurrentState == AddyLiveState.Error ? Color.FromArgb(255, 69, 58)
                            : AddyLive.CurrentState == AddyLiveState.Speaking ? Color.FromArgb(255, 179, 64)
                            : AddyLive.CurrentState == AddyLiveState.Listening ? Color.FromArgb(48, 209, 88)
                            : AddyLive.CurrentState == AddyLiveState.Connecting || AddyLive.CurrentState == AddyLiveState.Thinking ? Color.FromArgb(100, 180, 255)
                            : Color.FromArgb(165, 130, 255);
                        int sa = (int)(220 * grown);
                        float badgeY = (ready || reply)
                            ? drop.Top + Math.Max(S.IdleSize.Height + 3 * s, 23 * s)
                            : drop.Top + Math.Max(S.IdleSize.Height + 30 * s, 52 * s);
                        if (ready || listening || thinking || compactLive || (reply && (AddyLive.IsActive || isErrBanner)))
                        {
                            S.Dot(g, IslandSheet.A(dotC, sa), cx - g.MeasureString(stText, S.Small).Width / 2f - 8 * s, badgeY + 7.5f * s, 5 * s);
                            S.Say(g, stText, S.Small, S.Gray(sa), new RectangleF(drop.Left + 44 * s, badgeY, drop.Width - 88 * s, 17 * s), StringAlignment.Center);
                        }
                        if (hasCaption && !reply)
                        {
                            using (var cb = new SolidBrush(S.White((int)(235 * grown))))
                            using (var csf = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                                g.DrawStringAA(liveCaption, S.Small, cb, new RectangleF(drop.Left + 22 * s, badgeY + 19 * s, drop.Width - 44 * s, 18 * s), csf);
                        }
                        if (showWaveBars)
                        {
                            float[] bars = new float[16];
                            AddyLive.GetWaveform(bars);
                            float bw = 3 * s, barGap = 2.5f * s, totalW = bars.Length * (bw + barGap) - barGap;
                            float wx = cx - totalW / 2f, wy = drop.Bottom - 12 * s;
                            for (int bi = 0; bi < bars.Length; bi++)
                            {
                                float wave = bars[bi] * 0.75f + 0.12f * (float)Math.Abs(Math.Sin(t * 7 + bi * 0.45));
                                float bh = (3 + 10 * Math.Min(1f, wave)) * s;
                                Color bc = AddyLive.CurrentState == AddyLiveState.Speaking ? Color.FromArgb(sa, 255, 185, 80) : Color.FromArgb(sa, 120, 185, 255);
                                using (var br = new SolidBrush(bc))
                                    g.FillRectangle(br, wx + bi * (bw + barGap), wy - bh / 2f, bw, bh);
                            }
                        }
                    }

                    // the light along the bottom edge: a flash as an answer lands or Addy leaves, then a soft remainder
                    float edge = Math.Max(flash, replyW * 0.28f) * grown;
                    Glow(g, cx, drop.Bottom, drop.Width * 1.05f, (26 + 34 * flash) * s, Color.FromArgb((int)(215 * Unit(edge)), 175, 195, 255));
                    Glow(g, cx, drop.Bottom, drop.Width * 0.6f, (10 + 12 * flash) * s, Color.FromArgb((int)(230 * Unit(flash * grown)), 255, 248, 240));
                    g.Restore(inside);

                    // the rim, brightest underneath
                    using (var rim = new Pen(Color.White, 1.3f * s))
                        Gradient(g, path, drop, new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb((int)(14 * grown), 255, 255, 255), Color.FromArgb((int)(40 * grown), 255, 255, 255), Color.FromArgb((int)((70 + 120 * orbW) * grown), 255, 255, 255) }, new[] { 0f, 0.4f, 0.75f, 1f }, rim);
                }
                using (var path = Layered.RoundedRect(island, island.Height / 2f - 0.5f))
                using (var black = new SolidBrush(Color.Black)) g.FillPath(black, path);

                if (!ready) S.AddHit(Rectangle.Round(drop), Listen); // a tap on Addy starts or stops listening
                // Draw Close (X) and History toggle icons AFTER drop hit so reverse-order hit-testing prioritizes them cleanly.
                if (!closed && grown > 0.35f && drop.Width > 160 * s)
                {
                    int sa = (int)(220 * grown);
                    var closeBtn = new RectangleF(drop.Right - 30 * s, drop.Top + 10 * s, 20 * s, 20 * s);
                    bool closeHot = closeBtn.Contains(S.Pointer);
                    S.Round(g, closeBtn, 10 * s, IslandSheet.A(Color.FromArgb(closeHot ? 75 : 36, 255, 255, 255), sa));
                    using (var xp = new Pen(S.White(sa), 1.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        float cbx = closeBtn.Left + closeBtn.Width / 2f, cby = closeBtn.Top + closeBtn.Height / 2f, d = 3.6f * s;
                        g.DrawLine(xp, cbx - d, cby - d, cbx + d, cby + d);
                        g.DrawLine(xp, cbx + d, cby - d, cbx - d, cby + d);
                    }
                    S.AddHit(Rectangle.Round(closeBtn), () => { if (AddyLive.IsActive) AddyLive.StopSession(true); S.Dismiss(false); });

                    if (AddyLive.IsActive || asked.Length > 0 || answer.Length > 0)
                    {
                        var histBtn = new RectangleF(drop.Right - 55 * s, drop.Top + 10 * s, 20 * s, 20 * s);
                        bool histHot = histBtn.Contains(S.Pointer);
                        Color hbFill = showHistory ? Color.FromArgb(180, 10, 132, 255) : Color.FromArgb(histHot ? 64 : 30, 255, 255, 255);
                        S.Round(g, histBtn, 10 * s, IslandSheet.A(hbFill, sa));
                        using (var hp = new Pen(S.White(sa), 1.4f * s) { StartCap = LineCap.Round })
                        {
                            float hbx = histBtn.Left + histBtn.Width / 2f, hby = histBtn.Top + histBtn.Height / 2f;
                            g.DrawLine(hp, hbx - 4 * s, hby - 3 * s, hbx + 4 * s, hby - 3 * s);
                            g.DrawLine(hp, hbx - 4 * s, hby, hbx + 4 * s, hby);
                            g.DrawLine(hp, hbx - 4 * s, hby + 3 * s, hbx + 1.5f * s, hby + 3 * s);
                        }
                        S.AddHit(Rectangle.Round(histBtn), () => { showHistory = !showHistory; S.Changed(); });
                    }
                }
                if (ready && !closed)
                {
                    int shown = (int)(255 * Unit((drop.Width - 250 * s) / (140 * s)) * readyW);
                    float line = drop.Top + 62 * s;
                    Field(g, new RectangleF(drop.Left + 34 * s, line - 17 * s, drop.Width - 96 * s, 34 * s), askFont, shown);
                    Mic(g, drop.Right - 40 * s, line, s, shown);
                }
                if (entry.IsEmpty) return;
                int fade = (int)(255 * shownField);
                if (reply)
                {
                    float room = 82 * s;
                    if (AddyLive.IsActive)
                    {
                        var endBtn = new RectangleF(entry.Right - 108 * s, entry.Top + 6 * s, 64 * s, entry.Height - 12 * s);
                        S.Button(g, endBtn, "End", Color.FromArgb(255, 90, 90), fade, () => { AddyLive.StopSession(true); turn++; answer = ""; asked = ""; input.Clear(); searched = ""; S.ScrollTop(); });
                        room = 152 * s;
                    }
                    else if (AddyTalk.On)
                    {
                        var again = new RectangleF(entry.Right - 172 * s, entry.Top + 6 * s, 128 * s, entry.Height - 12 * s);
                        S.Button(g, again, "New conversation", Color.FromArgb(120, 180, 255), fade, () => { AddyTalk.Clear(); turn++; answer = ""; asked = ""; input.Clear(); searched = ""; S.ScrollTop(); });
                        room = 214 * s;
                    }
                    Field(g, new RectangleF(entry.Left + 34 * s, entry.Top, entry.Width - room, entry.Height), S.Row, fade);
                    if (following || AddyLive.IsActive) S.Round(g, new RectangleF(entry.Right - 37 * s, entry.Top + entry.Height / 2 - 15 * s, 30 * s, 30 * s), 15 * s, IslandSheet.A(Color.FromArgb(110 + (int)(130 * amp), AddyLive.MicMuted ? 255 : 150, 90, AddyLive.MicMuted ? 90 : 255), fade));
                    Mic(g, entry.Right - 22 * s, entry.Top + entry.Height / 2, s * 0.75f, fade);
                    return;
                }
                if (find) { Results(g, entry, fade); return; }
                // Suggestions are drawn once into a layer and blended each frame: drawn live they cost ~6 ms of every frame.
                float px = IslandCfg.Scale, wideAt = Math.Max(1, layerWide), cell0 = wideAt * 0.22f;
                int lw = (int)Math.Ceiling(wideAt * px), lh = (int)Math.Ceiling(128 * s * px);
                if (apps.Count == 0) return;
                if (layer == null || layer.Width != lw || layer.Height != lh) BuildLayer(lw, lh, wideAt, s, px);
                float left = (float)(Math.Round((cx - wideAt / 2) * px) / px), topY = (float)(Math.Round(entry.Top * px) / px);
                for (int i = 0; i < apps.Count; i++)
                {
                    float x = left + wideAt * (0.15f + 0.2333f * i), size = 60 * s, y = topY + 24 * s;
                    var cell = new RectangleF(x - cell0 / 2, y - 8 * s, cell0, size + 40 * s);
                    if (cell.Contains(S.Pointer)) S.Round(g, cell, 18 * s, IslandSheet.A(Color.FromArgb(24, 255, 255, 255), fade));
                    Item open = apps[i].App;
                    S.AddHit(Rectangle.Round(cell), () => S.CloseThen(() => { DockForm dock = DockForm.Instance; if (dock != null) dock.AddyActivate(open); }));
                }
                S.BlitClipped(g, layer, new PointF(left, topY), entry, fade);
            }

            Surface layer;
            float layerWide; // the width the suggestions come to rest in

            void BuildLayer(int w, int h, float full, float s, float us)
            {
                if (layer != null) layer.Dispose();
                layer = IslandCfg.NewSurface(w, h);
                using (Graphics g = layer.Begin())
                {
                    g.ScaleTransform(us, us);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Typography.Prepare(g);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    for (int i = 0; i < apps.Count; i++)
                    {
                        float x = full * (0.15f + 0.2333f * i), size = 60 * s, y = 24 * s, cw = full * 0.22f;
                        g.DrawImage(apps[i].Picture, Rectangle.Round(new RectangleF(x - size / 2, y, size, size)));
                        S.Say(g, apps[i].Name, S.Caption, S.White(255), new RectangleF(x - cw / 2 - 5 * s, y + size + 6 * s, cw + 10 * s, 18 * s), StringAlignment.Center);
                    }
                }
            }

            void Field(Graphics g, RectangleF box, Font font, int a)
            {
                input.Draw(g, box, font, S.White(a), IslandSheet.A(Color.FromArgb(110, 170, 255), a), S.Gray(a * 4 / 5), "Search or Ask " + AddyMemory.AssistantName, true);
                if (a > 40) S.AddHit(Rectangle.Round(box), () => { input.Click(S.Pointer.X); S.Changed(); });
            }

            // The outline microphone at the end of a field.
            void Mic(Graphics g, float x, float y, float s, int a)
            {
                var spot = new RectangleF(x - 18 * s, y - 18 * s, 36 * s, 36 * s);
                if (spot.Contains(S.Pointer)) S.Round(g, spot, spot.Width / 2, IslandSheet.A(Color.FromArgb(36, 255, 255, 255), a));
                using (var pen = new Pen(S.Gray(a), 2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var capsule = Layered.RoundedRect(new RectangleF(x - 4.5f * s, y - 12 * s, 9 * s, 16 * s), 4.5f * s))
                {
                    g.DrawPath(pen, capsule);
                    g.DrawArc(pen, x - 8.5f * s, y - 8 * s, 17 * s, 17 * s, 5, 170);
                    g.DrawLine(pen, x, y + 9 * s, x, y + 12.5f * s);
                    g.DrawLine(pen, x - 4.5f * s, y + 12.5f * s, x + 4.5f * s, y + 12.5f * s);
                }
                if (a > 40) S.AddHit(Rectangle.Round(spot), Listen);
            }

            bool toEnd;
            bool spoken, following; // the question came by voice; the microphone is open for a follow-up
            Button_ extra;

            sealed class Button_ { public string Label; public Action Press; }

            void Finished()
            {
                bool command = answer != AddyNoProvider;
                if (command) AddyTalk.Add(asked, answer);
                toEnd = true;
                if (spoken && command && AddyTalk.On && !following) FollowUp();
            }

            // As on iOS: after a spoken question the microphone stays open for the next one. Silence closes it.
            void FollowUp()
            {
                following = true; level = 0;
            }

            string copied;
            double copiedUntil;
            bool byModel; // the answer shown was written by the on-device model

            void Copy(string text)
            {
                try { Clipboard.SetText(text); copied = text; copiedUntil = clock.Elapsed.TotalSeconds + 1.4; until = Math.Max(until, copiedUntil + 0.1); }
                catch (Exception e) { Program.Log("Addy copy: " + e.Message); }
                S.Changed();
            }

            // Likely next questions for the answer on screen.
            string[] Chips()
            {
                if (byModel) return new[] { "Tell me more", "Shorter" };
                switch (AddyTalk.Topic)
                {
                    case "weather": return new[] { "Tomorrow" };
                    case "volume": return new[] { "Louder", "Quieter" };
                    case "brightness": return new[] { "Brighter", "Dimmer" };
                    default: return new string[0];
                }
            }

            // The turns before the one being shown.
            List<AddyTurn> Earlier()
            {
                var l = AddyTalk.Turns;
                if (l.Count > 0 && l[l.Count - 1].Q == asked) l.RemoveAt(l.Count - 1);
                return l;
            }

            // Earlier turns (question on the right in a bubble, answer under it, dimmed) and then this question's bubble.
            // Returns the height used; draws only when asked to.
            float Thread(Graphics g, List<AddyTurn> before, float x, float y, float w, int a, bool draw)
            {
                if (before.Count == 0 && !(AddyLive.IsActive && asked.Length > 0)) return 0;
                float s = S.Ds, used = 0;
                Action<string> bubble = q =>
                {
                    string text = Typography.Safe(q);
                    float bw = Math.Min(w, g.MeasureString(text, S.Caption).Width + 24 * s);
                    if (draw)
                    {
                        var r = new RectangleF(x + w - bw, y + used, bw, 24 * s);
                        S.Round(g, r, 12 * s, IslandSheet.A(Color.FromArgb(200, 10, 110, 235), a));
                        S.Say(g, text, S.Caption, S.White(a), r, StringAlignment.Center);
                    }
                    used += 32 * s;
                };
                foreach (AddyTurn t in before)
                {
                    bubble(t.Q);
                    string text = Typography.Safe(t.A);
                    Font f = Typography.FontFor(S.Row, text);
                    float h = Math.Min(120 * s, g.MeasureString(text, f, (int)w).Height + 2);
                    if (draw && a > 40)
                    {
                        // only what is inside the panel can be tapped
                        var spot = RectangleF.Intersect(new RectangleF(x, y + used, w, h), new RectangleF(drop.Left, drop.Top + 34 * s, drop.Width, Math.Max(0, drop.Height - 40 * s)));
                        string full = t.A;
                        if (spot.Height > 8) S.AddHit(Rectangle.Round(spot), () => Copy(full));
                    }
                    if (draw)
                        using (var b = new SolidBrush(S.Gray(a)))
                        using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                            g.DrawStringAA(text, f, b, new RectangleF(x, y + used, w, h), sf);
                    used += h + 10 * s;
                }
                bubble(asked);
                return used;
            }

            // The forecast already saved on this PC, on a night-blue card lit from below.
            void WeatherCard(Graphics g, RectangleF r, int a)
            {
                WxData d = WeatherFeed.Data;
                if (d == null || a < 3) return;
                float s = S.Ds;
                using (var path = Layered.RoundedRect(r, 26 * s))
                {
                    Gradient(g, path, r, new[] { Color.FromArgb(a, 12, 10, 36), Color.FromArgb(a, 42, 42, 76), Color.FromArgb(a, 96, 110, 150) }, new[] { 0f, 0.65f, 1f }, null);
                    var state = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    Glow(g, r.Left + r.Width / 2, r.Bottom + 4 * s, r.Width * 0.9f, 44 * s, Color.FromArgb(a * 170 / 255, 200, 220, 255));
                    g.Restore(state);
                }
                float x = r.Left + 20 * s, half = r.Width / 2 - 20 * s;
                S.Say(g, WeatherFeed.Where().Name, S.Row, S.White(a), new RectangleF(x, r.Top + 14 * s, half, 22 * s));
                S.Say(g, WeatherFeed.Deg(d.Temp) + "°", S.Huge, S.White(a), new RectangleF(x - 4 * s, r.Top + 38 * s, half, 52 * s));
                S.Say(g, WidgetCondition(d.Code), S.Row, S.Gray(a), new RectangleF(r.Left + r.Width / 2, r.Top + 50 * s, half, 20 * s), StringAlignment.Far);
                if (d.DMax != null && d.DMax.Length > 0 && d.DMin != null && d.DMin.Length > 0)
                    S.Say(g, "H:" + WeatherFeed.Deg(d.DMax[0]) + "° L:" + WeatherFeed.Deg(d.DMin[0]) + "°", S.Row, S.Gray(a), new RectangleF(r.Left + r.Width / 2, r.Top + 70 * s, half, 20 * s), StringAlignment.Far);
            }
        }
    }
}
