namespace FolderTiles;

/// <summary>
/// The set of tiles the user has selected. Each change replaces the set (never edits it in place) and updates the
/// tiles' own flags, so tiles only ever need to look at themselves to draw correctly.
/// </summary>
internal sealed class TileSelection
{
    private HashSet<FolderTile> selected = new();

    public IReadOnlyCollection<FolderTile> Items => selected;

    public bool Contains(FolderTile tile) => selected.Contains(tile);

    public void Set(IEnumerable<FolderTile> tiles)
    {
        var next = tiles.ToHashSet();
        if (!next.SetEquals(selected)) Apply(next);
    }

    public void Toggle(FolderTile tile)
    {
        var next = new HashSet<FolderTile>(selected);
        if (!next.Remove(tile)) next.Add(tile);
        Apply(next);
    }

    public void Remove(FolderTile tile)
    {
        if (!selected.Contains(tile)) return;
        Apply(selected.Where(other => other != tile).ToHashSet());
    }

    public void Clear() => Set([]);

    private void Apply(HashSet<FolderTile> next)
    {
        var previous = selected;
        selected = next;

        foreach (var tile in previous.Union(next))
        {
            tile.IsSelected = next.Contains(tile);
            tile.CanArrange = next.Count > 1 && next.Contains(tile); // arranging needs at least two tiles
        }
    }
}
