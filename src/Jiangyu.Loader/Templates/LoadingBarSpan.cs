namespace Jiangyu.Loader.Templates;

/// <summary>
/// Steps added to the game's loading bar for work the game does not count. The bar is filled to
/// progress / (max - 1) and the game adds 1 for each step of its own, so raising the max by the
/// added steps leaves room for them ahead of the steps still to come.
/// </summary>
internal readonly record struct LoadingBarSpan(float Start, int Steps)
{
    /// <summary>The span to put between <paramref name="progress"/> and the game's remaining
    /// steps, so that it takes <paramref name="share"/> of the two together. Null when there is
    /// nothing to put it ahead of.</summary>
    public static LoadingBarSpan? Open(float progress, int max, double share)
    {
        var remaining = max - 1 - progress;
        if (remaining <= 0 || share is not (> 0 and < 1))
            return null;
        return new LoadingBarSpan(progress, (int)Math.Ceiling(remaining * share / (1 - share)));
    }

    /// <summary>The progress that shows <paramref name="fraction"/> of the span as done.</summary>
    public float At(double fraction) => Start + Steps * (float)Math.Clamp(fraction, 0, 1);
}
