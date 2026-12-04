namespace VoxDeck.App.Models;

public sealed class Category
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = "#8E9AAF";
    public int Order { get; set; } = 0;
    /// <summary>Optional hotkey that jumps straight to this category.</summary>
    public string Hotkey { get; set; } = string.Empty;
}
