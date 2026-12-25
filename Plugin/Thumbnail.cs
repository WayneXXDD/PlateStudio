using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace PlateStudio;

internal static class Thumbnail
{
    // Called from Draw. Acquire our own reference before the first await.
    public static async Task<byte[]?> CaptureAsync(ITextureReadbackProvider readback, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return null;

        try
        {
            using var portrait = RetainPortrait();
            if (portrait is null)
                return null;

            var png = readback.GetSupportedImageEncoderInfos()
                .FirstOrDefault(codec => codec.MimeTypes.Contains("image/png", StringComparer.OrdinalIgnoreCase));
            if (png is null)
                return null;

            using var buffer = new MemoryStream();
            await readback.SaveToStreamAsync(portrait, png.ContainerGuid, buffer,
                leaveWrapOpen: true, leaveStreamOpen: true, cancellationToken: token).ConfigureAwait(false);
            if (token.IsCancellationRequested || !buffer.TryGetBuffer(out var bytes) ||
                bytes.Count < 33 || !bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]))
                return null;

            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An unavailable renderer or codec should never prevent saving the plate.
            return null;
        }
    }

    private static unsafe IDalamudTextureWrap? RetainPortrait()
    {
        if (!PlateCapture.TryGetStorage(out var storage, out _))
            return null;

        var texture = storage->PortraitTexture;
        if (texture == null || texture->D3D11Texture2D == null || texture->D3D11ShaderResourceView == null ||
            texture->ActualWidth is < 16 or > 2048 || texture->ActualHeight is < 16 or > 2048)
            return null;

        IDalamudTextureWrap borrowed = new BorrowedView(new ImTextureID(texture->D3D11ShaderResourceView),
            (int)texture->ActualWidth, (int)texture->ActualHeight);
        return borrowed.CreateWrapSharingLowLevelResource();
    }

    private sealed class BorrowedView(ImTextureID handle, int width, int height) : IDalamudTextureWrap
    {
        public ImTextureID Handle => handle;
        public int Width => width;
        public int Height => height;
        public void Dispose() { } // The original reference belongs to the game.
    }
}
