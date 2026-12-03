namespace Wander.App.ViewModels;

/// <summary>One tile of a folder's inside in the preview: a file's thumbnail, or the "..." of the rest.</summary>
public sealed record InsideTile(string? Path, double Size, string Hint, bool IsMore);
