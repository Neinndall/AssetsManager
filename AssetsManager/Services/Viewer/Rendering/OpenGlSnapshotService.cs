using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using AssetsManager.Utils;
using AssetsManager.Services.Core;
using Silk.NET.OpenGL;

namespace AssetsManager.Services.Viewer.Rendering
{
    /// <summary>
    /// Renders lossless UHD snapshots through a temporary OpenGL framebuffer.
    /// The caller owns scene rendering and must invoke Capture while its GL context is active.
    /// </summary>
    public sealed class OpenGlSnapshotService
    {
        private const int UhdWidth = 3840;
        private const int UhdHeight = 2160;

        internal sealed record SnapshotRequest(string FilePath, int Width, int Height);

        internal static async Task<SnapshotRequest> RequestUhdSnapshotAsync(
            TopLevel topLevel, bool viewportReady, int sourceWidth, int sourceHeight, string name, LogService log)
        {
            if (!viewportReady || sourceWidth <= 0 || sourceHeight <= 0 || topLevel?.StorageProvider == null)
            {
                log?.LogWarning("The OpenGL viewport is not ready for high-definition capture.");
                return null;
            }

            string fileName = string.Join("_", (string.IsNullOrWhiteSpace(name) ? "Viewport" : name)
                .Split(Path.GetInvalidFileNameChars()));

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Viewport Snapshot",
                SuggestedFileName = $"{fileName}_{DateTime.Now:yyyyMMdd_HHmmss}.png",
                DefaultExtension = "png",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("PNG Image") { Patterns = new[] { "*.png" } }
                }
            });
            if (file == null) return null;

            (int width, int height) = CalculateUhdSize(sourceWidth, sourceHeight);
            ImageExportUtils.ValidateDimensions(width, height);
            return new SnapshotRequest(file.Path.LocalPath, width, height);
        }

        internal void ProcessPendingSnapshot(
            ref SnapshotRequest pending, GL gl, int restoreWidth, int restoreHeight,
            Action<int, int> renderScene, LogService log)
        {
            SnapshotRequest request = pending;
            if (request == null) return;
            pending = null;
            try
            {
                Bitmap snapshot = Capture(gl, request.Width, request.Height, restoreWidth, restoreHeight,
                    () => renderScene(request.Width, request.Height));
                _ = SaveWithFeedbackAsync(snapshot, request.FilePath, log);
            }
            catch (Exception ex)
            {
                log?.LogError(ex, $"Failed to render high-definition snapshot to {request.FilePath}");
            }
        }

        private async Task SaveWithFeedbackAsync(Bitmap snapshot, string filePath, LogService log)
        {
            try
            {
                using (snapshot)
                {
                    await SaveAsync(snapshot, filePath);
                    log?.LogInteractiveSuccess($"Snapshot saved ({snapshot.PixelSize.Width}x{snapshot.PixelSize.Height})",
                        filePath, Path.GetFileName(filePath));
                }
            }
            catch (Exception ex)
            {
                log?.LogError(ex, $"Failed to save high-definition snapshot to {filePath}");
            }
        }

        public static (int Width, int Height) CalculateUhdSize(int sourceWidth, int sourceHeight)
        {
            if (sourceWidth <= 0 || sourceHeight <= 0)
                throw new ArgumentOutOfRangeException(nameof(sourceWidth), "Snapshot source dimensions must be positive.");

            double scale = Math.Min((double)UhdWidth / sourceWidth, (double)UhdHeight / sourceHeight);
            return (
                Math.Max(1, (int)Math.Round(sourceWidth * scale)),
                Math.Max(1, (int)Math.Round(sourceHeight * scale)));
        }

        public Bitmap Capture(
            GL gl,
            int width,
            int height,
            int restoreWidth,
            int restoreHeight,
            Action renderScene)
        {
            ArgumentNullException.ThrowIfNull(gl);
            ArgumentNullException.ThrowIfNull(renderScene);
            ImageExportUtils.ValidateDimensions(width, height);

            gl.GetInteger(GLEnum.ReadFramebufferBinding, out int previousReadFramebuffer);
            gl.GetInteger(GLEnum.DrawFramebufferBinding, out int previousDrawFramebuffer);
            gl.GetInteger(GLEnum.RenderbufferBinding, out int previousRenderbuffer);
            int samples = Math.Max(0, gl.GetInteger(GLEnum.Samples));
            uint framebuffer = 0;
            uint colorRenderbuffer = 0;
            uint depthRenderbuffer = 0;
            uint resolveFramebuffer = 0;
            uint resolveColor = 0;

            try
            {
                framebuffer = gl.GenFramebuffer();
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
                colorRenderbuffer = CreateAttachment(gl, InternalFormat.Rgba8, FramebufferAttachment.ColorAttachment0, width, height, samples);
                depthRenderbuffer = CreateAttachment(gl, InternalFormat.Depth24Stencil8, FramebufferAttachment.DepthStencilAttachment, width, height, samples);

                GLEnum status = gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
                if (status != GLEnum.FramebufferComplete)
                    throw new InvalidOperationException($"OpenGL snapshot framebuffer is incomplete: {status}.");

                renderScene();

                if (samples > 0)
                {
                    resolveFramebuffer = gl.GenFramebuffer();
                    gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, resolveFramebuffer);
                    resolveColor = CreateAttachment(gl, InternalFormat.Rgba8, FramebufferAttachment.ColorAttachment0, width, height, 0);
                    status = gl.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer);
                    if (status != GLEnum.FramebufferComplete)
                        throw new InvalidOperationException($"OpenGL snapshot resolve framebuffer is incomplete: {status}.");
                    gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
                    bool scissor = gl.IsEnabled(EnableCap.ScissorTest);
                    if (scissor) gl.Disable(EnableCap.ScissorTest);
                    try
                    {
                        gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
                    }
                    finally
                    {
                        if (scissor) gl.Enable(EnableCap.ScissorTest);
                    }
                }
                gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, samples > 0 ? resolveFramebuffer : framebuffer);

                byte[] pixels = GC.AllocateUninitializedArray<byte>(checked(width * height * 4));
                gl.ReadPixels<byte>(0, 0, (uint)width, (uint)height, GLEnum.Bgra, GLEnum.UnsignedByte, out pixels[0]);
                FlipRows(pixels, width, height);

                var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                using (var fb = bitmap.Lock())
                {
                    Marshal.Copy(pixels, 0, fb.Address, pixels.Length);
                }
                return bitmap;
            }
            finally
            {
                gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, (uint)previousReadFramebuffer);
                gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, (uint)previousDrawFramebuffer);
                gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, (uint)previousRenderbuffer);
                if (resolveColor != 0) gl.DeleteRenderbuffer(resolveColor);
                if (resolveFramebuffer != 0) gl.DeleteFramebuffer(resolveFramebuffer);
                if (depthRenderbuffer != 0) gl.DeleteRenderbuffer(depthRenderbuffer);
                if (colorRenderbuffer != 0) gl.DeleteRenderbuffer(colorRenderbuffer);
                if (framebuffer != 0) gl.DeleteFramebuffer(framebuffer);

                gl.Viewport(0, 0, (uint)Math.Max(1, restoreWidth), (uint)Math.Max(1, restoreHeight));
            }
        }

        public Task SaveAsync(Bitmap snapshot, string filePath, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            return ImageExportUtils.SaveBitmapAsPngAsync(snapshot, filePath, cancellationToken);
        }

        private static uint CreateAttachment(GL gl, InternalFormat format, FramebufferAttachment attachment, int width, int height, int samples)
        {
            uint renderbuffer = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
            if (samples > 0)
                gl.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, (uint)samples, format, (uint)width, (uint)height);
            else
                gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, format, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, attachment, RenderbufferTarget.Renderbuffer, renderbuffer);
            return renderbuffer;
        }

        private static void FlipRows(byte[] pixels, int width, int height)
        {
            int stride = checked(width * 4);
            byte[] row = new byte[stride];
            for (int top = 0, bottom = height - 1; top < bottom; top++, bottom--)
            {
                int topOffset = top * stride;
                int bottomOffset = bottom * stride;
                System.Buffer.BlockCopy(pixels, topOffset, row, 0, stride);
                System.Buffer.BlockCopy(pixels, bottomOffset, pixels, topOffset, stride);
                System.Buffer.BlockCopy(row, 0, pixels, bottomOffset, stride);
            }
        }
    }
}
