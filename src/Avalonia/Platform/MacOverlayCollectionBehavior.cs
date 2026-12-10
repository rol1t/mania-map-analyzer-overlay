namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

internal static class MacOverlayCollectionBehavior
{
    internal static nuint ForOverlay(nuint original, bool stageManagerSupported)
    {
        const nuint allSpaces = 1 << 0;
        const nuint moveToActiveSpace = 1 << 1;
        const nuint fullScreenPrimary = 1 << 7;
        const nuint fullScreenAuxiliary = 1 << 8;
        const nuint fullScreenNone = 1 << 9;
        const nuint stageManagerPrimary = 1 << 16;
        const nuint stageManagerAuxiliary = 1 << 17;
        const nuint allApplications = 1 << 18;

        var behavior = (original & ~(moveToActiveSpace | fullScreenPrimary | fullScreenNone)) | allSpaces | fullScreenAuxiliary;
        return stageManagerSupported ? (behavior & ~(stageManagerPrimary | stageManagerAuxiliary)) | allApplications : behavior;
    }
}
