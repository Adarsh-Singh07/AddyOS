// Settings > Dynamic Island > Image and PDF tools.

using System;
using System.Collections.Generic;
using System.Linq;

namespace MacDock
{
    // One drop-down: its entries, the selected one, and what picking an entry does (done: the value has settled).
    sealed class ImageChoice
    {
        public Func<string[]> Labels;
        public Func<int> Index;
        public Action<int, Action> Pick;

        // The presets, the current value when it is not one of them, then "Custom…" which asks for a value.
        static ImageChoice Values(Func<string[]> presets, Func<string> get, Action<string> set, Func<string, string> label, Action<Action> ask)
        {
            Func<List<string>> values = () => { var l = presets().ToList(); if (!l.Contains(get())) l.Add(get()); return l; };
            return new ImageChoice
            {
                Labels = () => values().Select(label).Concat(new[] { "Custom…" }).ToArray(),
                Index = () => values().IndexOf(get()),
                Pick = (i, done) => { var l = values(); if (i < l.Count) { set(l[i]); done(); } else ask(done); }
            };
        }

        public static ImageChoice SizeLimit()
        {
            return Values(() => ImageTools.KbPresets.Select(k => k.ToString()).ToArray(), () => ImageTools.TargetKb.ToString(),
                v => ImageTools.TargetKb = int.Parse(v), v => v + " KB", ImageToolUi.AskKb);
        }

        public static ImageChoice PixelSize()
        {
            return Values(() => ImageTools.SizePresets, () => ImageTools.PixelSize, v => ImageTools.PixelSize = v, ImageTools.SizeLabel, ImageToolUi.AskSize);
        }

        public static ImageChoice SaveTo()
        {
            return new ImageChoice
            {
                Labels = () => ImageTools.OutDir == null ? new[] { "Next to the original", "Choose folder…" }
                    : new[] { "Next to the original", ImageToolUi.FolderName(ImageTools.OutDir), "Choose folder…" },
                Index = () => ImageTools.OutDir == null ? 0 : 1,
                Pick = (i, done) =>
                {
                    if (i == 0) { ImageTools.OutDir = null; done(); }
                    else if (ImageTools.OutDir != null && i == 1) done();
                    else ImageToolUi.AskFolder(done);
                }
            };
        }
    }

    sealed partial class SettingsForm
    {
        // The same pop-up button the rest of Settings uses; it updates in place, so the page keeps its scroll position.
        SetRow ImageRow(SetCard card, string label, ImageChoice choice)
        {
            var row = new SetRow(label);
            var pk = new SetPicker();
            Action show = () => { if (pk.IsDisposed) return; pk.Options = choice.Labels(); pk.Index = choice.Index(); };
            show();
            pk.Changed += n => choice.Pick(n, show);
            row.SetWidget(pk);
            return card.Add(row);
        }

        void ImageToolsSettings()
        {
            Head("Image and PDF tools");
            SetCard c = NewCard();
            HubToggle(c, "Reduce file size card", "island-imgreduce", false);
            HubToggle(c, "Convert file card", "island-imgconvert", false);
            ImageRow(c, "Size limit", ImageChoice.SizeLimit());
            ImageRow(c, "Exact pixel size", ImageChoice.PixelSize());
            ImageRow(c, "Save results to", ImageChoice.SaveTo());
            Note("Drag images or PDFs onto the island to get Reduce size and Convert tiles. The same tools are dock widgets under Settings > Widgets. Originals are never changed. The reducer keeps resolution and text where it can, and says so when it has to lower quality.");
        }
    }
}
