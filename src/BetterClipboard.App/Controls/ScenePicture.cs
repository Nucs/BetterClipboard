using BetterClipboard.Core.WhatsNew;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// One picture or clip of the What's new window (CLAUDE.md §2.96), drawn from its description for whatever moment
/// <see cref="Draw"/> is given: it has no clock of its own, so it can be held, wound back and shown at its telling moment.
/// </summary>
/// <remarks>
/// <para>
/// Its owner gives it its size (<see cref="Place"/>) and cuts off what stands out: this canvas does neither, because a picture that
/// slides in is moved as a whole and must not be cut at its own edges.
/// </para>
/// <para>No part of what a screen reader reads: the line under the picture says what it shows. UI thread only.</para>
/// </remarks>
public sealed partial class ScenePicture : Canvas
{
    private readonly SceneStage stage;

    /// <summary>Makes a picture; its files are asked for by the first <see cref="Place"/>.</summary>
    /// <param name="scene">What to draw.</param>
    /// <param name="pictures">The version's pictures.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    internal ScenePicture(PictureScene scene, ScenePictures pictures)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(pictures);
        Scene = scene;
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        stage = SceneStage.For(scene, this, pictures);
    }

    /// <summary>What it draws.</summary>
    internal PictureScene Scene { get; }

    /// <summary>Whether its looks' names stand beside it already (<see cref="LooksPlace.NamesBesidePicture"/>).</summary>
    internal bool NamesBesidePicture => stage.NamesBesidePicture;

    /// <summary>Completes once its pictures show, for an owner that waits with showing it. Never faults.</summary>
    internal Task Ready => stage.Ready;

    /// <summary>Gives it its size.</summary>
    /// <param name="width">The box's width in DIPs.</param>
    /// <param name="height">The box's height in DIPs.</param>
    internal void Place(double width, double height)
    {
        Width = width;
        Height = height;
        stage.Place(width, height);
    }

    /// <summary>Shows a moment.</summary>
    /// <param name="time">The moment, in milliseconds.</param>
    internal void Draw(double time) => stage.Draw(time);

    /// <summary>Asks for its pictures in the size they are drawn at now (<see cref="SceneStage.Sharpen"/>).</summary>
    internal void Sharpen() => stage.Sharpen();
}
