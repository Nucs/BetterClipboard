// The lab's own target windows: the text controls of WinForms and WPF, which thousands of programs are made of.
using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using WpfControls = System.Windows.Controls;

namespace DropHand;

/// <summary>Two windows of text controls, each with a button that puts them back into their first state.</summary>
internal static class Targets
{
    /// <summary>Shows both until they are closed.</summary>
    /// <param name="unaware">Only the WinForms one, in a process that knows nothing of the screen's scale (started with <c>__COMPAT_LAYER=DpiUnaware</c>).</param>
    public static void Run(bool unaware)
    {
        if (unaware)
        {
            RunForms("BC-TEST WinForms unaware");
            return;
        }

        var wpf = new Thread(RunWpf) { IsBackground = true };
        wpf.SetApartmentState(ApartmentState.STA);
        wpf.Start();
        RunForms("BC-TEST WinForms");
    }

    /// <summary>The WinForms window.</summary>
    /// <param name="title">Its title.</param>
    private static void RunForms(string title)
    {
        var form = new Form { Text = title, StartPosition = FormStartPosition.Manual, Location = new Point(700, 60), ClientSize = new Size(520, 476), Font = new Font("Segoe UI", 11) };
        Control[] boxes =
        {
            new TextBox { Name = "wf-line", Bounds = new Rectangle(12, 12, 480, 28) },
            new TextBox { Name = "wf-multi", Multiline = true, Bounds = new Rectangle(12, 50, 480, 70) },
            new RichTextBox { Name = "wf-rich", Bounds = new Rectangle(12, 130, 480, 70) },
            new TextBox { Name = "wf-readonly", ReadOnly = true, Bounds = new Rectangle(12, 210, 480, 28) },
            new TextBox { Name = "wf-password", UseSystemPasswordChar = true, Bounds = new Rectangle(12, 248, 480, 28) },
            new ComboBox { Name = "wf-combo", Bounds = new Rectangle(12, 286, 480, 28) },
            new Label { Name = "wf-label", Text = Program.Before, Bounds = new Rectangle(12, 324, 300, 28) },
            new OwnField { Name = "wf-own", Bounds = new Rectangle(12, 396, 480, 28) },
            new TextBox { Name = "wf-slow", AllowDrop = true, Bounds = new Rectangle(12, 434, 480, 28) },
        };

        // A program that takes drops and is slow at it: whoever dragged waits until it is done.
        var slow = (TextBox)boxes[boxes.Length - 1];
        slow.DragEnter += (_, drag) => drag.Effect = DragDropEffects.Copy;
        slow.DragDrop += (_, drag) =>
        {
            Thread.Sleep(900);
            slow.SelectionStart = slow.GetCharIndexFromPosition(slow.PointToClient(new Point(drag.X, drag.Y)));
            slow.SelectedText = (string)drag.Data.GetData(DataFormats.UnicodeText);
        };
        var clicks = new Button { Name = "wf-button", Text = "clicked 0", Bounds = new Rectangle(12, 360, 200, 32) };
        int count = 0;
        clicks.Click += (_, _) => clicks.Text = $"clicked {++count}";
        var reset = new Button { Name = "reset", Text = "reset", Bounds = new Rectangle(300, 360, 100, 32) };
        void Reset()
        {
            foreach (var box in boxes)
            {
                box.Text = Program.Before;
            }

            count = 0;
            clicks.Text = "clicked 0";
        }

        reset.Click += (_, _) => Reset();
        form.Controls.AddRange(boxes);
        form.Controls.Add(clicks);
        form.Controls.Add(reset);
        form.Shown += (_, _) => Reset();
        Application.Run(form);
    }

    /// <summary>
    /// A field of a program that draws everything itself: Windows' text pointer over it is all that tells from outside. Every character has a cell of the
    /// same width; a click puts the caret, Ctrl+V pastes there. Its name for accessibility is its text, so that the hand can read it.
    /// </summary>
    private sealed class OwnField : Control
    {
        /// <summary>A character's width, in pixels.</summary>
        public const int Cell = 12;

        /// <summary>Where the caret stands.</summary>
        private int caret;

        /// <summary>Makes the field.</summary>
        public OwnField()
        {
            Cursor = Cursors.IBeam;
            BackColor = Color.White;
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }

        /// <inheritdoc/>
        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            AccessibleName = Text;
            caret = Math.Min(caret, Text.Length);
            Invalidate();
        }

        /// <inheritdoc/>
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            caret = Math.Max(0, Math.Min(Text.Length, (e.X + (Cell / 2)) / Cell));
            Invalidate();
        }

        /// <inheritdoc/>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.V)
            {
                string text = Clipboard.GetText();
                Text = Text.Insert(caret, text);
                caret += text.Length;
                Invalidate();
            }
        }

        /// <inheritdoc/>
        protected override void OnPaint(PaintEventArgs e)
        {
            for (int index = 0; index < Text.Length; index++)
            {
                e.Graphics.DrawString(Text[index].ToString(), Font, Brushes.Black, index * Cell, 3);
            }

            e.Graphics.DrawRectangle(Pens.Gray, 0, 0, Width - 1, Height - 1);
            e.Graphics.DrawLine(Pens.Red, caret * Cell, 4, caret * Cell, Height - 5);
        }
    }

    /// <summary>The WPF window.</summary>
    private static void RunWpf()
    {
        var line = new WpfControls.TextBox { Name = "line", Margin = new System.Windows.Thickness(8) };
        var multi = new WpfControls.TextBox { Name = "multi", AcceptsReturn = true, Height = 70, Margin = new System.Windows.Thickness(8) };
        var rich = new WpfControls.RichTextBox { Name = "rich", Height = 70, Margin = new System.Windows.Thickness(8) };
        var reset = new WpfControls.Button { Content = "reset", Width = 100 };
        foreach (var (box, id) in new (System.Windows.FrameworkElement, string)[] { (line, "wpf-line"), (multi, "wpf-multi"), (rich, "wpf-rich"), (reset, "reset") })
        {
            System.Windows.Automation.AutomationProperties.SetAutomationId(box, id);
        }

        void Reset()
        {
            line.Text = multi.Text = Program.Before;
            // The document stays the same one: UI Automation goes on reading the one it found first, and would never see what a drop
            // brings into another, nor where its letters stand.
            rich.Document.Blocks.Clear();
            rich.Document.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(Program.Before)));
        }

        reset.Click += (_, _) => Reset();
        var panel = new WpfControls.StackPanel { Children = { line, multi, rich, reset } };
        var window = new System.Windows.Window { Title = "BC-TEST WPF", Width = 520, Height = 360, Left = 700, Top = 60, FontSize = 16, Content = panel };
        Reset();
        new System.Windows.Application().Run(window);
    }
}
