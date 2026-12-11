namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed class ProgressPlayerSelection
{
    private string? _preferredPlayer;

    internal string? PreferredPlayer => _preferredPlayer;

    internal string? Resolve(IEnumerable<string> availablePlayers, string? requestedPlayer, string? selectedPlayer,
        bool allowSinglePlayerFallback)
    {
        if (!string.IsNullOrWhiteSpace(requestedPlayer))
        {
            _preferredPlayer = requestedPlayer.Trim();
        }

        var players = availablePlayers as IReadOnlyList<string> ?? availablePlayers.ToArray();
        var preferred = Normalize(requestedPlayer) ?? Normalize(selectedPlayer) ?? _preferredPlayer;
        if (preferred is not null)
        {
            return players.FirstOrDefault(player => string.Equals(player, preferred, StringComparison.OrdinalIgnoreCase));
        }

        return allowSinglePlayerFallback && players.Count == 1 ? players[0] : null;
    }

    internal void Remember(string? player)
    {
        if (!string.IsNullOrWhiteSpace(player))
        {
            _preferredPlayer = player.Trim();
        }
    }

    private static string? Normalize(string? player) => string.IsNullOrWhiteSpace(player) ? null : player.Trim();
}
