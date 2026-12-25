using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Editing;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Shells;
using BetterClipboard.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace BetterClipboard.App.Views;

/// <summary>
/// The panel's editor (the owner's request, 2026-11-27: "add support for Edit via menu context on clipboard cards, it will
/// open up in preview"; CLAUDE.md §2.71): a card's text, edited in the text viewer and saved back into the history.
/// </summary>
/// <remarks>
/// <para>
/// <b>Opening.</b> Edit in a card's menu, F2 on the selected card, or the viewer's own Edit button (F2 there): the text
/// viewer (ClipboardFlyout.TextPreview.cs) becomes the editor in place — the same dimmed screen and document, the card's
/// header, its toolbar replaced by Save, Save as copy and Discard changes, its text by a plain text box in the code font. The
/// cards the owner chose (<see cref="ClipEdits.CanEdit"/>): text, links, colors, paths, formatted text (its plain text) and
/// file lists (one path per line). Never a picture.
/// </para>
/// <para>
/// <b>Saving</b> (Ctrl+S, the owner's "Save only": it saves and goes back to the list with the saved card selected). A card
/// the clipboard alone gave is changed in place — its place, pin and groups kept, marked "edited" — and Save as copy
/// (Ctrl+Shift+S) adds a new card instead. A card another app keeps (a Notepad++ tab, an archived prompt, a command of the
/// shells' or Win+R's, an Everything pick, a screenshot's text) is never changed: its edit always becomes a new card, so the
/// app's own later updates of the original arrive as before (the owner: "Any edits to something from another source should
/// create a copy"). The worker decides again when it saves (<see cref="ClipHistoryService.SaveEditAsync"/>); the editor's
/// buttons follow its answer to the same question (<see cref="AppController.MustSaveEditAsCopyAsync"/>).
/// </para>
/// <para>
/// <b>Drafts and changes from outside</b> (the owner's "Keep the draft, a change from outside is ignored while editing, when
/// change detected prompt user to decide if to discard changed and reload or keep editing"). The editor closing with changes
/// keeps them (<see cref="KeepEditDraft"/>; the card shows a mark, Edit brings them back), and so does the app exiting while
/// it is open (<see cref="KeepUnsavedEditForExit"/>, before the history stops). The text the user types is never
/// replaced from outside: when the card's text changes in the history while it is edited (a Notepad++ tab updated, another
/// copy merged in) or since the draft was kept, a bar asks — Reload (the changes go) or Keep editing. A card deleted meanwhile
/// can still be saved, as a new card.
/// </para>
/// <para>
/// <b>Text.</b> A stored card is edited from its <c>CF_UNICODETEXT</c> exactly as copied; its own line breaks come back when
/// it is saved (<see cref="ClipEdits.LineEndingOf"/>; the text box itself keeps CR alone). At most
/// <see cref="ClipEdits.MaxChars"/> characters: the text box takes text slowly on the UI thread, like RichEdit.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>Segoe Fluent Icons Edit (E70F, a pencil; checked by rendering): the card menu's Edit.</summary>
    private const string EditGlyph = "\uE70F";

    /// <summary>
    /// A saved card the list must select once a reload lists it (the save's change starts a reload, OnHistoryChanged), or
    /// <see langword="null"/>.
    /// </summary>
    private long? pendingEditSelection;

    /// <summary>The editor inside an open text viewer: its controls and what it knows about the edit.</summary>
    private sealed class EditSession
    {
        /// <summary>The key a draft of this edit is kept under (<see cref="ClipItemViewModel.EditKey"/>).</summary>
        public required string Key { get; init; }

        /// <summary>The text box being edited.</summary>
        public required TextBox Box { get; init; }

        /// <summary>
        /// The editor's toolbar and its bar, in the document's toolbar row (the viewer's own toolbar is hidden meanwhile).
        /// </summary>
        public required FrameworkElement Panel { get; init; }

        /// <summary>Save: in place, or as a new card where the card must not change (<see cref="MustCopy"/>).</summary>
        public required Button SaveButton { get; init; }

        /// <summary>Save as copy: a new card, the original left as it is (hidden where Save already makes one).</summary>
        public required Button SaveCopyButton { get; init; }

        /// <summary>Discard changes: the edit and its draft go, the editor closes.</summary>
        public required Button DiscardButton { get; init; }

        /// <summary>The bar under the toolbar: a draft brought back, a change from outside, a refusal.</summary>
        public required InfoBar Bar { get; init; }

        /// <summary>The text size in percent, next to its buttons (the viewer's own label is hidden with its toolbar).</summary>
        public required TextBlock SizeLabel { get; init; }

        /// <summary>Whether the card is a file list: its text is paths, one per line, saved as a file list.</summary>
        public required bool IsFiles { get; init; }

        /// <summary>Where a new card made from the edit comes from: the original card's app, so it stays in its tab.</summary>
        public required SourceAppInfo? Source { get; init; }

        /// <summary>The document inside the app (a Notepad++ tab's name), for a new card's caption.</summary>
        public required string? SourceTitle { get; init; }

        /// <summary>
        /// The card's text when the edit started, or when the user last took the text from outside (Reload, Keep editing):
        /// what "changed" is measured against.
        /// </summary>
        public string BaseText { get; set; } = string.Empty;

        /// <summary>The card's content hash that goes with <see cref="BaseText"/>.</summary>
        public string BaseHash { get; set; } = string.Empty;

        /// <summary>The line break the card's text uses, written back on saving (<see cref="ClipEdits.LineEndingOf"/>).</summary>
        public string LineEnding { get; set; } = "\r\n";

        /// <summary>Whether an edit must become a new card: another app keeps the card, or it was deleted meanwhile.</summary>
        public bool MustCopy { get; set; }

        /// <summary>Whether the card left the history while it was edited: saving keeps the text as a new card.</summary>
        public bool Gone { get; set; }

        /// <summary>Whether the text is in the box (until then nothing can be saved or kept).</summary>
        public bool Loaded { get; set; }

        /// <summary>Whether a save is under way (its own change events must not look like a change from outside).</summary>
        public bool Saving { get; set; }

        /// <summary>Whether the edit was saved or discarded: closing keeps no draft.</summary>
        public bool Done { get; set; }

        /// <summary>Whether a status update is queued (one per turn of the dispatcher, however fast the typing).</summary>
        public bool UpdateQueued { get; set; }

        /// <summary>Whether the text differs from the card's (line breaks aside).</summary>
        public bool Dirty => Loaded && !ClipEdits.SameText(Box.Text, BaseText);
    }

    /// <summary>Adds Edit (F2) to a card menu, for a card the editor can open. Queued, so the editor opens after the menu closed.</summary>
    /// <param name="menu">The card menu.</param>
    /// <param name="item">The card.</param>
    private void AddEditItem(MenuFlyout menu, ClipItemViewModel item)
    {
        if (item.CanEdit)
        {
            menu.Items.Add(MenuItem(UiText.Translate("Edit"), EditGlyph, "F2", () => DispatcherQueue.TryEnqueueGuarded(() => EditCard(item))));
        }
    }

    /// <summary>
    /// Edit (the card menu's item, F2): opens the editor for a card — the card's open viewer becomes the editor, an editor
    /// already open on it takes the keyboard, anything else opens anew.
    /// </summary>
    /// <param name="card">The card.</param>
    private void EditCard(ClipItemViewModel card)
    {
        if (!card.CanEdit)
        {
            return;
        }

        HidePeek();
        if (textViewer is { } open && open.Card == card)
        {
            if (open.Edit is null)
            {
                _ = EnterEditModeAsync(open);
            }
            else
            {
                FocusOpenViewer();
            }

            return;
        }

        _ = ShowTextEditorAsync(card);
    }

    /// <summary>Opens the text viewer for a card and turns it into the editor at once.</summary>
    /// <param name="card">The card.</param>
    /// <returns>A task completing when the text is in the editor or could not be (failures are logged and shown, never thrown).</returns>
    private async Task ShowTextEditorAsync(ClipItemViewModel card)
    {
        // Typed into: a panel shown without the keyboard takes it now, the usual way (ClipboardFlyout.Focusless.cs).
        TakeKeyboard("the editor");
        if (Root.XamlRoot is null)
        {
            return;
        }

        HideTextPeek();

        // An editor open on another card keeps its changes as a draft as it closes.
        CloseTextViewer();
        var state = OpenTextViewerPopup(card, controller.Settings.Current);
        await EnterEditModeAsync(state);
    }

    /// <summary>
    /// Turns an open viewer into the editor: its toolbar and text surface give way to the editor's, the card's text is read
    /// afresh, and a draft kept for the card comes back with a bar that says so.
    /// </summary>
    /// <param name="state">The viewer.</param>
    /// <returns>A task completing when the text is in the editor or could not be (failures are logged and shown, never thrown).</returns>
    private async Task EnterEditModeAsync(TextViewerState state)
    {
        if (textViewer != state || state.Edit is not null || !state.Card.CanEdit)
        {
            return;
        }

        // From the viewer the panel has the keyboard already; asked again, it costs nothing.
        TakeKeyboard("the editor");

        // The viewer's own load or redraw stops: its continuation must not show the text over the editor's.
        state.Work.Cancel();
        state.Work = new CancellationTokenSource();
        var token = state.Work.Token;
        var card = state.Card;

        if (textViewerPresenter is { } presenter)
        {
            state.Content.Children.Remove(presenter.View);
        }

        state.Toolbar.Visibility = Visibility.Collapsed;
        state.Status.Text = string.Empty;
        state.Ring.Visibility = Visibility.Visible;
        state.Ring.IsActive = true;

        var edit = BuildEditSession(state);
        state.Edit = edit;
        Grid.SetRow(edit.Panel, 1);
        state.Layout.Children.Add(edit.Panel);

        // Under the ring, hidden until it holds the text.
        state.Content.Children.Insert(0, edit.Box);
        try
        {
            // Read afresh, not the viewer's prepared text: that one has its line breaks made LF, and may be cut to a page.
            var text = await LoadEditTextAsync(card, token).ConfigureAwait(true);
            bool mustCopy = await controller.MustSaveEditAsCopyAsync(card.Entry).ConfigureAwait(true);
            if (textViewer != state || state.Edit != edit || token.IsCancellationRequested)
            {
                return;
            }

            state.Ring.IsActive = false;
            state.Ring.Visibility = Visibility.Collapsed;
            var draft = controller.GetEditDraft(edit.Key);
            if (text is null && draft is null)
            {
                ShowTextViewerProblem(state, UiText.Translate("This text could not be loaded."));
                return;
            }

            if (text is { Length: > ClipEdits.MaxChars })
            {
                ShowTextViewerProblem(state, UiText.Format($"Too long to edit here: {text.Length:N0} characters (at most {ClipEdits.MaxChars:N0})."));
                return;
            }

            // A draft whose card is gone (deleted, or its text could not be read) still shows: saving keeps it as a new card.
            edit.Gone = text is null;
            edit.BaseText = text ?? string.Empty;
            edit.BaseHash = card.Entry.ContentHash;
            edit.LineEnding = ClipEdits.LineEndingOf(edit.BaseText);
            edit.MustCopy = mustCopy || edit.Gone;
            bool restore = draft is not null && !ClipEdits.SameText(draft.Text, edit.BaseText);
            edit.Box.Text = restore ? draft!.Text : edit.BaseText;
            if (restore)
            {
                // Where the caret was when the draft was kept (its end when not known), so the first key typed goes on
                // there: at the start, as a fresh edit has it, it landed before the draft's text (seen in the QA).
                edit.Box.Select(Math.Clamp(draft!.Caret ?? draft.Text.Length, 0, edit.Box.Text.Length), 0);
            }

            edit.Box.Visibility = Visibility.Visible;
            edit.Loaded = true;

            if (draft is not null && !restore)
            {
                // Nothing left to bring back: the draft says what the card says now.
                controller.RemoveEditDraft(edit.Key);
            }
            else if (restore && edit.Gone)
            {
                ShowEditGone(state, edit);
            }
            else if (restore && draft!.BaseHash != edit.BaseHash)
            {
                // The card changed since the draft was kept: the draft is what shows, and the bar asks.
                ShowOutsideChange(state, edit, edit.BaseText, edit.BaseHash);
            }
            else if (restore)
            {
                var discard = new Button { Content = UiText.Translate("Discard changes") };
                discard.Click += (_, _) => DiscardEdit(state, edit);
                ShowEditBar(edit, UiText.Translate("Your unsaved changes are back."), null, InfoBarSeverity.Informational, discard);
            }

            AppLog.Info($"Editing card {card.Id}{(restore ? " (an unsaved edit brought back)" : string.Empty)}.");
            UpdateEditor(state, edit);
            edit.Box.Focus(FocusState.Programmatic);
        }
        catch (OperationCanceledException)
        {
            // Closed while loading.
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Opening the editor failed: {ex.Message}");
            if (textViewer == state)
            {
                state.Ring.IsActive = false;
                state.Ring.Visibility = Visibility.Collapsed;
                ShowTextViewerProblem(state, UiText.Translate("This text could not be loaded."));
            }
        }
    }

    /// <summary>Builds the editor's controls for an open viewer: its text box, toolbar and bar.</summary>
    /// <param name="state">The viewer.</param>
    /// <returns>The session, its controls not placed yet.</returns>
    private EditSession BuildEditSession(TextViewerState state)
    {
        var card = state.Card;
        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = state.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,

            // The editor's font (Settings › Panel › Text font, its own when Font per place gives it one; CLAUDE.md §2.79).
            FontFamily = new FontFamily(controller.CopiedTextFonts.Editor),
            FontSize = CurrentTextStyle(state.TextSize).CodeSize,
            MaxLength = ClipEdits.MaxChars,

            // Prose checks are noise in code and paths, and Windows' spelling engine stays loaded once a box used it
            // (CLAUDE.md §2.45).
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(box, UiText.Translate("Text being edited"));

        // The three buttons that act on the text stay hidden until it is in the box (UpdateEditor shows them, labelled): while
        // it loads, and when it is refused (too long to edit, or not loadable), there is nothing to save or discard. Shown
        // from the start, Save had no label yet and drew as an empty pill, and stayed so beside a refusal (seen in the QA,
        // 2026-12-05).
        var save = new Button { Padding = new Thickness(12, 4, 12, 5), Style = OverlayStyle("AccentButtonStyle"), IsEnabled = false, Visibility = Visibility.Collapsed };
        var saveCopy = new Button { Content = UiText.Translate("Save as copy"), Padding = new Thickness(10, 4, 10, 5), IsEnabled = false, Visibility = Visibility.Collapsed };
        ToolTipService.SetToolTip(saveCopy, UiText.Translate("Save the edit as a new card; this card stays as it is (Ctrl+Shift+S)"));
        var discard = new Button { Content = UiText.Translate("Discard changes"), Padding = new Thickness(10, 4, 10, 5), IsEnabled = false, Visibility = Visibility.Collapsed };
        ToolTipService.SetToolTip(discard, UiText.Translate("Discard the changes and close the editor"));
        var wrap = new ToggleButton { Content = UiText.Translate("Wrap"), IsChecked = state.Wrap, Padding = new Thickness(10, 4, 10, 5) };
        ToolTipService.SetToolTip(wrap, UiText.Translate("Wrap long lines (off: scroll sideways)"));
        var sizeDown = new Button { Content = "A−", Padding = new Thickness(8, 4, 8, 5) };
        var sizeUp = new Button { Content = "A+", Padding = new Thickness(8, 4, 8, 5) };
        AutomationProperties.SetName(sizeDown, UiText.Translate("Smaller text"));
        AutomationProperties.SetName(sizeUp, UiText.Translate("Larger text"));
        ToolTipService.SetToolTip(sizeDown, UiText.Translate("Smaller text (Ctrl+Minus)"));
        ToolTipService.SetToolTip(sizeUp, UiText.Translate("Larger text (Ctrl+Plus)"));
        var sizeLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Center, FontSize = 12 };
        var sizePanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { sizeDown, sizeLabel, sizeUp } };

        var toolbar = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(saveCopy, 1);
        Grid.SetColumn(discard, 2);
        Grid.SetColumn(wrap, 4);
        Grid.SetColumn(sizePanel, 5);
        toolbar.Children.Add(save);
        toolbar.Children.Add(saveCopy);
        toolbar.Children.Add(discard);
        toolbar.Children.Add(wrap);
        toolbar.Children.Add(sizePanel);

        var bar = new InfoBar { IsOpen = false, IsClosable = true, Margin = new Thickness(0, 0, 0, 8) };
        var panel = new StackPanel { Children = { toolbar, bar } };

        var edit = new EditSession
        {
            Key = card.EditKey,
            Box = box,
            Panel = panel,
            SaveButton = save,
            SaveCopyButton = saveCopy,
            DiscardButton = discard,
            Bar = bar,
            SizeLabel = sizeLabel,
            IsFiles = card.Kind == ClipKind.Files,
            Source = EditSourceOf(card),
            SourceTitle = card.Prompt is null && card.Command is null && card.Pick is null ? card.Entry.SourceTitle : null,
        };
        sizeLabel.Text = $"{state.TextSize * 100:0} %";

        save.Click += (_, _) => _ = SaveEditAsync(state, edit, asCopy: edit.MustCopy);
        saveCopy.Click += (_, _) => _ = SaveEditAsync(state, edit, asCopy: true);
        discard.Click += (_, _) => DiscardEdit(state, edit);
        wrap.Click += (_, _) =>
        {
            state.Wrap = wrap.IsChecked == true;
            box.TextWrapping = state.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            controller.Settings.Update(s => s with { TextViewerWrap = state.Wrap });
        };
        sizeDown.Click += (_, _) => ChangeViewerTextSize(state, -TextSizeStep);
        sizeUp.Click += (_, _) => ChangeViewerTextSize(state, TextSizeStep);
        box.TextChanged += (_, _) => QueueEditorUpdate(state, edit);
        box.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(EditBox_PreviewKeyDown), handledEventsToo: false);

        // A bar's button (Reload, Keep editing) or its close button takes the keyboard while it is pressed, and leaves the
        // tree with the bar: the keyboard then lands nowhere a key reaches (seen in the QA: the box lost its focus after
        // Reload). Once the bar closes, for whatever reason, the text gets it back, so typing goes on in the box. Not after
        // the editor ended (Discard, a save, the viewer closed): nothing is typed there any more.
        bar.Closed += (_, _) =>
        {
            if (textViewer == state && state.Edit == edit && !edit.Done)
            {
                box.Focus(FocusState.Programmatic);
            }
        };
        return edit;
    }

    /// <summary>
    /// The text a card is edited from: an archived prompt's and a shell command's with CRLF line breaks (what goes onto the
    /// clipboard), an Everything pick's path, a stored card's own (<see cref="AppController.GetEditTextAsync"/>).
    /// </summary>
    /// <param name="card">The card.</param>
    /// <param name="token">Cancels a read whose editor closed.</param>
    /// <returns>The text, or <see langword="null"/> when it is gone.</returns>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    private async Task<string?> LoadEditTextAsync(ClipItemViewModel card, CancellationToken token)
    {
        if (card.Prompt is { } prompt)
        {
            return await controller.GetPromptTextAsync(prompt).ConfigureAwait(true) is { } text ? ShellCommand.ToClipboardText(text) : null;
        }

        if (card.Command is { } command)
        {
            return command.ClipboardText;
        }

        if (card.Pick is { } pick)
        {
            return pick.FullPath;
        }

        return card.Id > 0 ? await controller.GetEditTextAsync(card.Id, card.Kind, token).ConfigureAwait(true) : null;
    }

    /// <summary>
    /// Where a new card made from an edit of this card comes from: the agent, the shell or Everything for their tabs' cards
    /// (their tabs list it then), the stored card's own app otherwise, nothing for a card whose app is not known.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <returns>The source, or <see langword="null"/>.</returns>
    private static SourceAppInfo? EditSourceOf(ClipItemViewModel card)
    {
        if (card.Prompt is { } prompt)
        {
            return PromptAgents.SourceOf(prompt.Agent);
        }

        if (card.Command is { } command)
        {
            return ShellSources.For(command.Shell);
        }

        if (card.Pick is not null)
        {
            return new SourceAppInfo("Everything", null, "Everything");
        }

        if (card.Entry.SourceAppName is not { Length: > 0 } name)
        {
            return null;
        }

        // The store keeps the app's name and path, not its process name: the path's file name is that name.
        var path = card.Entry.SourceAppPath;
        var process = string.IsNullOrWhiteSpace(path) ? name : Path.GetFileNameWithoutExtension(path);
        return new SourceAppInfo(process, path, name);
    }

    /// <summary>Queues one update of the editor's buttons and status line for the end of this turn of the dispatcher.</summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    /// <remarks>
    /// Coalesced: telling whether a text of up to a million characters changed, and counting its lines, are a pass over it
    /// each; done once per turn, a burst of keys or a paste costs one.
    /// </remarks>
    private void QueueEditorUpdate(TextViewerState state, EditSession edit)
    {
        if (edit.UpdateQueued)
        {
            return;
        }

        edit.UpdateQueued = true;
        DispatcherQueue.TryEnqueueGuarded(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            edit.UpdateQueued = false;
            if (textViewer == state && state.Edit == edit)
            {
                UpdateEditor(state, edit);
            }
        });
    }

    /// <summary>
    /// Brings the editor's buttons and status line in step with its text: Save and Discard only for changes, Save as copy
    /// only where Save would not make one already, and the line under the text — lines, characters, whether there are
    /// changes, and what saving will do. The first call also shows the three buttons, hidden while the text loaded (a
    /// refused text never gets here, so they stay hidden beside the refusal: <see cref="BuildEditSession"/>).
    /// </summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    private static void UpdateEditor(TextViewerState state, EditSession edit)
    {
        bool dirty = edit.Dirty;
        bool canSave = edit.Loaded && dirty && !edit.Saving;
        edit.SaveButton.Content = edit.MustCopy ? UiText.Translate("Save as copy") : UiText.Translate("Save");
        ToolTipService.SetToolTip(edit.SaveButton, edit.MustCopy
            ? UiText.Translate("Save the edit as a new card (Ctrl+S)")
            : UiText.Translate("Save the changes in this card (Ctrl+S)"));
        edit.SaveButton.IsEnabled = canSave;
        edit.SaveButton.Visibility = Visibility.Visible;
        edit.DiscardButton.Visibility = Visibility.Visible;
        edit.SaveCopyButton.Visibility = edit.MustCopy ? Visibility.Collapsed : Visibility.Visible;
        edit.SaveCopyButton.IsEnabled = canSave;
        edit.DiscardButton.IsEnabled = edit.Loaded && dirty && !edit.Saving;

        var text = edit.Box.Text;
        int lines = 1;
        foreach (char ch in text)
        {
            // The text box keeps a line break as CR alone.
            if (ch == '\r')
            {
                lines++;
            }
        }

        var pieces = new List<string>(5)
        {
            UiText.Plural(lines, $"{lines:N0} line", $"{lines:N0} lines"),
            UiText.Plural(text.Length, $"{text.Length:N0} character", $"{text.Length:N0} characters"),
        };
        if (dirty)
        {
            pieces.Add(UiText.Translate("Unsaved changes"));
        }

        if (edit.MustCopy && !edit.Gone)
        {
            pieces.Add(UiText.Translate("Saved as a new card: the original stays as it is."));
        }

        if (edit.IsFiles)
        {
            pieces.Add(UiText.Translate("One full path per line."));
        }
        else if (state.Card.Kind == ClipKind.RichText)
        {
            pieces.Add(UiText.Translate("Saving keeps the text only, without its formatting."));
        }

        // One line of pieces: in a right-to-left language it reads from the count, at the right.
        state.Status.Text = UiText.JoinLine(" · ", pieces);
    }

    /// <summary>Applies the viewer's text size to the editor's text box and its label (Ctrl+wheel, Ctrl+=, Ctrl+-, the buttons).</summary>
    /// <param name="state">The viewer, its size changed.</param>
    /// <param name="edit">The editor.</param>
    private void ApplyEditorTextSize(TextViewerState state, EditSession edit)
    {
        edit.Box.FontSize = CurrentTextStyle(state.TextSize).CodeSize;
        edit.SizeLabel.Text = $"{state.TextSize * 100:0} %";
    }

    /// <summary>
    /// The editor's keys, before or after its text box saw them: Esc closes (keeping the changes as a draft), Ctrl+S saves,
    /// Ctrl+Shift+S saves as a new card, Ctrl+=, Ctrl+- and Ctrl+0 change the text size. Everything else is the text's.
    /// </summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    /// <param name="e">Key data (handled events too: the text box marks the keys it used).</param>
    private void EditorKeyDown(TextViewerState state, EditSession edit, KeyRoutedEventArgs e)
    {
        bool ctrl = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);
        switch (e.Key)
        {
            case VirtualKey.Escape:
                CloseTextViewer();
                e.Handled = true;
                break;
            case VirtualKey.S when ctrl && !e.KeyStatus.WasKeyDown:
                // A held Ctrl+S saves once: the editor closes after the first.
                _ = SaveEditAsync(state, edit, asCopy: shift || edit.MustCopy);
                e.Handled = true;
                break;
            case (VirtualKey)187 or VirtualKey.Add when ctrl: // '=' / '+' on the main keyboard (VK_OEM_PLUS), and the keypad's +
                ChangeViewerTextSize(state, TextSizeStep);
                e.Handled = true;
                break;
            case (VirtualKey)189 or VirtualKey.Subtract when ctrl: // '-' (VK_OEM_MINUS), and the keypad's -
                ChangeViewerTextSize(state, -TextSizeStep);
                e.Handled = true;
                break;
            case VirtualKey.Number0 or VirtualKey.NumberPad0 when ctrl:
                ChangeViewerTextSize(state, 0);
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// Tab in the editor's text types a tab (code and tables are indented with it) instead of moving the keyboard on; with
    /// Shift, Ctrl or Alt it keeps its usual meaning.
    /// </summary>
    /// <param name="sender">The text box.</param>
    /// <param name="e">Key data.</param>
    private void EditBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Tab || sender is not TextBox box ||
            IsKeyDown(VirtualKey.Shift) || IsKeyDown(VirtualKey.Control) || IsKeyDown(VirtualKey.Menu))
        {
            return;
        }

        int start = box.SelectionStart;
        box.SelectedText = "\t";
        box.Select(start + 1, 0);
        e.Handled = true;
    }

    /// <summary>
    /// Saves the edit (Save, Save as copy, Ctrl+S, Ctrl+Shift+S): a file list's lines are read as paths first, the text gets
    /// the card's own line breaks back, and the worker stores it in place or as a new card. Saved, the editor closes and the
    /// list selects the card that holds the edit; refused, it stays open and its bar says why.
    /// </summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    /// <param name="asCopy">Ask for a new card, whatever the card is.</param>
    /// <returns>A task completing when saved or refused (failures are logged and shown, never thrown).</returns>
    private async Task SaveEditAsync(TextViewerState state, EditSession edit, bool asCopy)
    {
        if (textViewer != state || state.Edit != edit || !edit.Loaded || edit.Saving || !edit.Dirty)
        {
            return;
        }

        var text = edit.Box.Text;
        IReadOnlyList<ClipFormatData> formats;
        if (edit.IsFiles)
        {
            var paths = ClipEdits.ParsePaths(text);
            if (paths.BadLine is int line)
            {
                SelectEditLine(edit, line);
                ShowEditBar(edit, UiText.Format($"Line {line:N0} is not a full path, such as C:\\Folder\\File.txt."), null, InfoBarSeverity.Error);
                return;
            }

            if (paths.Paths.Count == 0)
            {
                ShowEditBar(edit, UiText.Translate("Add at least one path, one per line."), null, InfoBarSeverity.Error);
                return;
            }

            formats = ClipEdits.FileFormats(paths.Paths);
        }
        else
        {
            formats = ClipEdits.TextFormats(ClipEdits.WithLineEnding(text, edit.LineEnding));
        }

        var capture = new ClipCapture
        {
            Formats = formats,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Origin = ClipOrigin.Edited,
            Source = edit.Source,
            SourceTitle = edit.SourceTitle,
        };

        // A card that is not stored (a prompt, a command, a pick) and a card deleted meanwhile name no entry: a new card.
        long? entryId = state.Card.Id > 0 && !edit.Gone ? state.Card.Id : null;
        edit.Saving = true;
        UpdateEditor(state, edit);
        try
        {
            var outcome = await controller.SaveEditAsync(new ClipEditRequest(capture, entryId, asCopy || edit.MustCopy)).ConfigureAwait(true);
            if (!outcome.Saved)
            {
                if (textViewer == state && state.Edit == edit)
                {
                    ShowEditBar(edit, RefusalText(outcome.Kind), null, InfoBarSeverity.Error);
                }

                return;
            }

            edit.Done = true;
            controller.RemoveEditDraft(edit.Key);
            if (textViewer == state && state.Edit == edit)
            {
                CloseTextViewer();
            }

            if (outcome.Entry is { } saved)
            {
                await SelectSavedCardAsync(saved.Id).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Saving an edit failed: {ex.Message}");
            if (textViewer == state && state.Edit == edit)
            {
                ShowEditBar(edit, UiText.Translate("Saving failed. Your changes are still here."), null, InfoBarSeverity.Error);
            }
        }
        finally
        {
            edit.Saving = false;
            if (textViewer == state && state.Edit == edit)
            {
                UpdateEditor(state, edit);
            }
        }
    }

    /// <summary>Words a refused save for the editor's bar.</summary>
    /// <param name="kind">Why it was refused.</param>
    /// <returns>The sentence.</returns>
    private static string RefusalText(ClipEditOutcomeKind kind) => kind switch
    {
        ClipEditOutcomeKind.Forgotten => UiText.Translate("Not saved: this text is forgotten forever (Settings › Privacy › Forgotten forever)."),
        ClipEditOutcomeKind.TooLarge => UiText.Translate("Not saved: it is larger than the largest item the history keeps (Settings › History)."),
        ClipEditOutcomeKind.Empty => UiText.Translate("Not saved: it holds nothing but white space."),
        _ => UiText.Translate("Not saved: this content cannot be stored as a card."),
    };

    /// <summary>Selects a line of the editor's text (the file list's line that is not a path), and gives the box the keyboard.</summary>
    /// <param name="edit">The editor.</param>
    /// <param name="line">The line, 1-based, counted the way <see cref="ClipEdits.ParsePaths"/> counts (any line break).</param>
    private static void SelectEditLine(EditSession edit, int line)
    {
        var text = edit.Box.Text;
        int start = 0;
        for (int i = 1; i < line && start < text.Length; i++)
        {
            int next = text.IndexOfAny(['\r', '\n'], start);
            if (next < 0)
            {
                start = text.Length;
                break;
            }

            // CR LF is one line break, as ParsePaths reads it.
            start = next + (next + 1 < text.Length && text[next] == '\r' && text[next + 1] == '\n' ? 2 : 1);
        }

        int end = text.IndexOfAny(['\r', '\n'], start);
        edit.Box.Select(start, (end < 0 ? text.Length : end) - start);
        edit.Box.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Discard changes (and the bar's Discard): the edit and its draft go, and the editor closes without keeping anything.
    /// </summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    private void DiscardEdit(TextViewerState state, EditSession edit)
    {
        if (textViewer != state || state.Edit != edit || edit.Saving)
        {
            return;
        }

        edit.Done = true;
        controller.RemoveEditDraft(edit.Key);
        CloseTextViewer();
    }

    /// <summary>
    /// The editor is closing (any way: Esc, the X, the backdrop, another window, the panel put away): changes it holds are
    /// kept as the card's draft, and a draft it brought back without changes left is dropped. A saved or discarded edit keeps
    /// nothing, and neither does one whose stored card left the history (no card is left to open it from).
    /// </summary>
    /// <param name="state">The viewer that closes.</param>
    private void KeepEditDraft(TextViewerState state)
    {
        if (state.Edit is not { Loaded: true, Done: false } edit || (edit.Gone && state.Card.Id > 0))
        {
            return;
        }

        if (edit.Dirty)
        {
            // The caret goes with the text, so typing goes on where it stopped when the draft comes back.
            controller.SetEditDraft(new EditDraft(edit.Key, edit.Box.Text, edit.BaseHash, DateTimeOffset.UtcNow, edit.Box.SelectionStart));
        }
        else
        {
            controller.RemoveEditDraft(edit.Key);
        }
    }

    /// <summary>
    /// The app is exiting (Exit, <c>--exit</c>, Windows' request to close for an update or a removal, a restart): an editor
    /// that is open keeps its unsaved change as its card's draft now, while the history still takes writes, and counts as
    /// done, so the window's own close later in the exit keeps nothing again. Nothing happens without an open editor.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why now.</b> The exit closes this window only after the history has stopped (<see cref="AppController.ExitAsync"/>:
    /// every integration and then the history worker first, the windows last). The editor closing then kept its draft as
    /// always, and the write was refused ("Writing the unsaved edits failed: The history service is shutting down.", twice):
    /// <c>--exit</c> with the editor open lost what was typed since the editor opened [verified 2026-12-05 in a test desktop,
    /// CLAUDE.md §2.71]. Windows' request to close takes the same exit when it reaches the tray icon first. The draft's write
    /// is queued at once (<see cref="AppController.SetEditDraft"/>), and the history drains what is queued before it stops.
    /// </para>
    /// <para>
    /// A save under way when the exit starts is left to its own course: the history drains it too. No draft is kept beside
    /// it, which would come back with a card that already holds its text (a draft left from before that says what its card
    /// says is dropped when the editor next opens it).
    /// </para>
    /// </remarks>
    public void KeepUnsavedEditForExit()
    {
        if (textViewer is not { Edit: { } edit } state)
        {
            return;
        }

        if (!edit.Saving)
        {
            KeepEditDraft(state);
        }

        edit.Done = true;
    }

    /// <summary>Shows the editor's bar.</summary>
    /// <param name="edit">The editor.</param>
    /// <param name="title">The bar's first words.</param>
    /// <param name="message">More words under them, or <see langword="null"/>.</param>
    /// <param name="severity">Its look.</param>
    /// <param name="actions">Buttons under the words (none: the bar only closes).</param>
    private static void ShowEditBar(EditSession edit, string title, string? message, InfoBarSeverity severity, params Button[] actions)
    {
        edit.Bar.Title = title;
        edit.Bar.Message = message ?? string.Empty;
        edit.Bar.Severity = severity;
        StackPanel? buttons = null;
        if (actions.Length > 0)
        {
            buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
            foreach (var action in actions)
            {
                // Each action closes the bar once it acted (its own Click handler runs first: added first).
                action.Click += (_, _) => edit.Bar.IsOpen = false;
                buttons.Children.Add(action);
            }
        }

        edit.Bar.Content = buttons;
        edit.Bar.IsOpen = true;
    }

    /// <summary>
    /// The card changed outside the editor — while it was edited, or since its draft was kept: the editor's text stays, and
    /// the bar asks. Reload puts the card's new text in the box (the changes go, and the draft with them); Keep editing keeps
    /// the box and measures changes against the new text from now on.
    /// </summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    /// <param name="newText">The card's text now.</param>
    /// <param name="newHash">Its content hash.</param>
    private void ShowOutsideChange(TextViewerState state, EditSession edit, string newText, string newHash)
    {
        var reload = new Button { Content = UiText.Translate("Reload") };
        reload.Click += (_, _) =>
        {
            if (textViewer != state || state.Edit != edit || edit.Saving)
            {
                return;
            }

            edit.BaseText = newText;
            edit.BaseHash = newHash;
            edit.LineEnding = ClipEdits.LineEndingOf(newText);
            edit.Box.Text = newText;
            controller.RemoveEditDraft(edit.Key);
            AppLog.Info($"Editor: card {state.Card.Id} reloaded after a change from outside.");
            UpdateEditor(state, edit);
        };
        var keep = new Button { Content = UiText.Translate("Keep editing") };
        keep.Click += (_, _) =>
        {
            edit.BaseText = newText;
            edit.BaseHash = newHash;
            UpdateEditor(state, edit);
        };
        ShowEditBar(
            edit,
            UiText.Translate("This card changed outside the editor."),
            UiText.Translate("Reload discards your changes and shows its new text."),
            InfoBarSeverity.Warning,
            reload,
            keep);
    }

    /// <summary>The edited card left the history: saving keeps the text as a new card, and the bar says so.</summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    private void ShowEditGone(TextViewerState state, EditSession edit)
    {
        edit.Gone = true;
        edit.MustCopy = true;
        ShowEditBar(edit, UiText.Translate("This card was deleted. Saving keeps your text as a new card."), null, InfoBarSeverity.Warning);
        UpdateEditor(state, edit);
    }

    /// <summary>
    /// A history change reached the panel (OnHistoryChanged, before anything else): a change of the card being edited is
    /// noticed — its text changed (the bar asks), or it left the history (it can still be saved, as a new card). The editor's
    /// own save raises the same changes; they are ignored while it runs, and the editor closes once it is saved.
    /// </summary>
    /// <param name="change">The change.</param>
    private void NoteEditorHistoryChange(ClipChangedEventArgs change)
    {
        if (textViewer is not { Edit: { Loaded: true, Done: false, Saving: false, Gone: false } edit } state || state.Card.Id <= 0)
        {
            return;
        }

        long id = state.Card.Id;
        switch (change.Kind)
        {
            case ClipChangeKind.Removed when change.EntryId == id:
                ShowEditGone(state, edit);
                break;
            case ClipChangeKind.Updated when change.Entry is { } entry && entry.Id == id && entry.ContentHash != edit.BaseHash:
                _ = NoticeOutsideChangeAsync(state, edit, entry);
                break;
            case ClipChangeKind.Reset:
                _ = RecheckEditedCardAsync(state, edit, id);
                break;
        }
    }

    /// <summary>After a reset (a clear, a prune, an import), asks the history whether the edited card is still there and the same.</summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    /// <param name="id">The card's id.</param>
    /// <returns>A task completing when checked (failures are logged, never thrown).</returns>
    private async Task RecheckEditedCardAsync(TextViewerState state, EditSession edit, long id)
    {
        try
        {
            var entry = await controller.History.GetEntryAsync(id).ConfigureAwait(true);
            if (textViewer != state || state.Edit != edit || edit.Done || edit.Saving || edit.Gone)
            {
                return;
            }

            if (entry is null)
            {
                ShowEditGone(state, edit);
            }
            else if (entry.ContentHash != edit.BaseHash)
            {
                await NoticeOutsideChangeAsync(state, edit, entry).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Checking the edited card after a history reset failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The edited card's text changed in the history: reads the new text and lets the bar ask (or, when the box already holds
    /// exactly that text, takes it as the new measure without asking).
    /// </summary>
    /// <param name="state">The viewer.</param>
    /// <param name="edit">The editor.</param>
    /// <param name="entry">The card's entry now.</param>
    /// <returns>A task completing when noticed (failures are logged, never thrown).</returns>
    private async Task NoticeOutsideChangeAsync(TextViewerState state, EditSession edit, ClipEntry entry)
    {
        try
        {
            var text = await controller.GetEditTextAsync(entry.Id, entry.Kind, state.Work.Token).ConfigureAwait(true);
            if (textViewer != state || state.Edit != edit || edit.Done || edit.Saving || edit.Gone)
            {
                return;
            }

            if (text is null)
            {
                ShowEditGone(state, edit);
                return;
            }

            if (ClipEdits.SameText(edit.Box.Text, text))
            {
                // The change made the card say what the box says: nothing to decide.
                edit.BaseText = text;
                edit.BaseHash = entry.ContentHash;
                UpdateEditor(state, edit);
                return;
            }

            AppLog.Info($"Editor: card {entry.Id} changed outside the editor; asking whether to reload.");
            ShowOutsideChange(state, edit, text, entry.ContentHash);
        }
        catch (OperationCanceledException)
        {
            // The editor closed.
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Reading the edited card's new text failed: {ex.Message}");
        }
    }

    /// <summary>
    /// After a save: selects the card that holds the edit, the way the owner chose ("Save only": back to the list with the
    /// edited card selected). A card the list shows already is selected at once; a new card once the reload the save started
    /// lists it (OnHistoryChanged); a card this tab does not list (an edited Win+R command is no run, an edit no longer
    /// matches the search) is shown in All.
    /// </summary>
    /// <param name="id">The saved card's id.</param>
    /// <returns>A task completing when selected or given up (failures are logged, never thrown).</returns>
    private async Task SelectSavedCardAsync(long id)
    {
        try
        {
            if (TrySelectCard(id))
            {
                return;
            }

            pendingEditSelection = id;
            if (reloadPending)
            {
                // The reload under way selects it.
                return;
            }

            await ViewModel.ReloadAsync().ConfigureAwait(true);
            if (pendingEditSelection != id)
            {
                return;
            }

            pendingEditSelection = null;
            if (!TrySelectCard(id))
            {
                await ShowSavedCardInAllAsync(id).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Selecting the saved card failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The saved card is not in the tab shown: shows All (as a selection from code, so the tab the panel remembers stays) and
    /// selects it there. A group view and a search stay as they are; a card they leave out stays unselected.
    /// </summary>
    /// <param name="id">The saved card's id.</param>
    /// <returns>A task completing when done.</returns>
    private async Task ShowSavedCardInAllAsync(long id)
    {
        if (!IsOpen || ViewModel.Filter == ClipFilter.All)
        {
            return;
        }

        SelectFilter(ClipFilter.All);
        await ViewModel.SettleSearchAsync().ConfigureAwait(true);
        TrySelectCard(id);
    }

    /// <summary>Selects the card of an entry and brings it into view, when the list shows it.</summary>
    /// <param name="id">The entry's id.</param>
    /// <returns>Whether the list shows it.</returns>
    private bool TrySelectCard(long id)
    {
        if (ViewModel.Items.FirstOrDefault(i => i.Id == id) is not { } card)
        {
            return false;
        }

        // Selected by code: the mouse resting over the list must not take the selection back before it moves.
        SuspendPointerSelection();
        ItemsList.SelectedItem = card;
        ItemsList.ScrollIntoView(card);
        return true;
    }

    /// <summary>The drafts changed: the listed cards' marks follow.</summary>
    /// <param name="sender">The controller.</param>
    /// <param name="e">Event data.</param>
    private void OnEditDraftsChanged(object? sender, EventArgs e)
    {
        foreach (var item in ViewModel.Items)
        {
            MarkDraft(item);
        }
    }

    /// <summary>Shows or hides a card's draft mark (<see cref="ClipItemViewModel.HasDraft"/>).</summary>
    /// <param name="item">The card.</param>
    private void MarkDraft(ClipItemViewModel item) => item.HasDraft = item.CanEdit && controller.HasEditDraft(item.EditKey);
}
