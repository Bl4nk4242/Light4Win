using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using NLog;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using FpsLogger = Ambilight.Util.FpsLogger;

namespace Ambilight.DesktopDuplication
{
    /// <summary>
    /// Captures one monitor with the DXGI Desktop Duplication API (Vortice.Windows bindings).
    /// The frame is downscaled on the GPU (mipmaps) before being copied to the CPU, which keeps
    /// the capture cheap even on 4K / 5K screens.
    /// </summary>
    /// <remarks>
    /// An instance becomes unusable when Windows takes the screen away (lock screen, UAC prompt,
    /// display mode change...): its methods then throw and a new instance has to be created.
    /// </remarks>
    public sealed class DesktopDuplicator : IDisposable
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        // Smallest frame handed to the CPU: the colour sampler only needs ~168x72 values
        private const int MinFrameWidth = 168;
        private const int MinFrameHeight = 108;

        private readonly ID3D11Device _device;
        private readonly ID3D11DeviceContext _context;
        private readonly IDXGIOutputDuplication _outputDuplication;

        // Size of the desktop images, taken from the captured textures themselves: always physical
        // pixels, whatever the Windows display scaling and the DPI awareness of the process
        private int _desktopWidth;
        private int _desktopHeight;

        // Mip level read back by the CPU, and its size
        private int _mipLevel;
        private int _frameWidth;
        private int _frameHeight;

        private ID3D11Texture2D _mipTexture;
        private ID3D11ShaderResourceView _mipTextureView;
        private ID3D11Texture2D _stagingTexture;

        private readonly FpsLogger _desktopFrameLogger = new FpsLogger("DesktopDuplication");

        /// <summary>
        /// Duplicates the output of the specified monitor on the specified graphics adapter.
        /// </summary>
        /// <param name="whichGraphicsCardAdapter">The adapter which contains the desired outputs.</param>
        /// <param name="whichOutputDevice">The output device to duplicate (i.e. monitor). Zero is usually the primary monitor.</param>
        /// <exception cref="DesktopDuplicationException">The screen cannot be captured right now.</exception>
        public DesktopDuplicator(int whichGraphicsCardAdapter, int whichOutputDevice)
        {
            try
            {
                using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

                Result found = factory.EnumAdapters1((uint)whichGraphicsCardAdapter, out IDXGIAdapter1 adapter);
                if (found.Failure)
                    throw new DesktopDuplicationException("Could not find the specified graphics card adapter.", found.Code);

                using (adapter)
                {
                    Result created = D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
                        new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 },
                        out _device, out _context);
                    if (created.Failure)
                        throw new DesktopDuplicationException($"Could not create the Direct3D 11 device ({Hex(created.Code)}).", created.Code);

                    found = adapter.EnumOutputs((uint)whichOutputDevice, out IDXGIOutput output);
                    if (found.Failure)
                        throw new DesktopDuplicationException("Could not find the specified output device.", found.Code);

                    using (output)
                    using (IDXGIOutput1 output1 = output.QueryInterface<IDXGIOutput1>())
                    {
                        // E_ACCESSDENIED while a secure desktop (lock screen, UAC prompt, Ctrl+Alt+Del) is shown
                        _outputDuplication = output1.DuplicateOutput(_device);
                    }
                }
            }
            catch (Exception ex)
            {
                // Release the device right away: creation is retried every second while the screen is locked
                Dispose();

                if (ex is DesktopDuplicationException) throw;
                if (ex is SharpGenException sharpGen && sharpGen.ResultCode == Vortice.DXGI.ResultCode.NotCurrentlyAvailable)
                    throw new DesktopDuplicationException(
                        "There is already the maximum number of applications using the Desktop Duplication API running, " +
                        "please close one of the applications and try again.", ex.HResult, ex);
                throw new DesktopDuplicationException($"Could not start the screen capture ({Hex(ex.HResult)}).", ex.HResult, ex);
            }
        }

        public bool IsDisposed { get; private set; }

        /// <summary>
        /// Retrieves the latest desktop image, or null when no new frame arrived within the timeout.
        /// </summary>
        /// <exception cref="DesktopDuplicationException">The duplication is lost; dispose this instance.</exception>
        public Bitmap GetLatestFrame(Bitmap reusableImage)
        {
            if (!RetrieveFrame()) return null;

            _desktopFrameLogger.TrackSingleFrame();
            return ProcessFrame(reusableImage);
        }

        private bool RetrieveFrame()
        {
            Result acquired = _outputDuplication.AcquireNextFrame(500, out _, out IDXGIResource desktopResource);
            if (acquired == Vortice.DXGI.ResultCode.WaitTimeout) return false;
            if (acquired.Failure)
                throw new DesktopDuplicationException($"Failed to acquire next frame ({Hex(acquired.Code)}).", acquired.Code);

            try
            {
                using ID3D11Texture2D desktopTexture = desktopResource.QueryInterface<ID3D11Texture2D>();
                Texture2DDescription description = desktopTexture.Description;
                if (_mipTexture == null || (int)description.Width != _desktopWidth || (int)description.Height != _desktopHeight)
                    CreateTextures((int)description.Width, (int)description.Height);

                _context.CopySubresourceRegion(_mipTexture, 0, 0, 0, 0, desktopTexture, 0);
            }
            finally
            {
                desktopResource.Dispose();
                _outputDuplication.ReleaseFrame();
            }

            // Downscale on the GPU, then copy the small mip level to the CPU readable texture
            _context.GenerateMips(_mipTextureView);
            _context.CopySubresourceRegion(_stagingTexture, 0, 0, 0, 0, _mipTexture, (uint)_mipLevel);
            return true;
        }

        /// <summary>(Re)creates the GPU textures for desktop images of the given size.</summary>
        private void CreateTextures(int width, int height)
        {
            _mipTextureView?.Dispose();
            _mipTexture?.Dispose();
            _stagingTexture?.Dispose();

            _desktopWidth = width;
            _desktopHeight = height;

            // Let the GPU do as much of the downscaling as possible: 5120x1440 -> 640x180, 3840x2160 -> 240x135
            _mipLevel = 0;
            while ((width >> (_mipLevel + 1)) >= MinFrameWidth && (height >> (_mipLevel + 1)) >= MinFrameHeight)
                _mipLevel++;
            _frameWidth = Math.Max(1, width >> _mipLevel);
            _frameHeight = Math.Max(1, height >> _mipLevel);

            _mipTexture = _device.CreateTexture2D(new Texture2DDescription
            {
                CPUAccessFlags = CpuAccessFlags.None,
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
                Format = Format.B8G8R8A8_UNorm,
                Width = (uint)width,
                Height = (uint)height,
                MiscFlags = ResourceOptionFlags.GenerateMips,
                MipLevels = (uint)_mipLevel + 1,
                ArraySize = 1,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default
            });
            _mipTextureView = _device.CreateShaderResourceView(_mipTexture);

            _stagingTexture = _device.CreateTexture2D(new Texture2DDescription
            {
                CPUAccessFlags = CpuAccessFlags.Read,
                BindFlags = BindFlags.None,
                Format = Format.B8G8R8A8_UNorm,
                Width = (uint)_frameWidth,
                Height = (uint)_frameHeight,
                MiscFlags = ResourceOptionFlags.None,
                MipLevels = 1,
                ArraySize = 1,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Staging // can be read by the CPU
            });

            Log.Info($"Capturing {width}x{height}, downscaled on the GPU to {_frameWidth}x{_frameHeight} (mip level {_mipLevel})");
        }

        private unsafe Bitmap ProcessFrame(Bitmap reusableImage)
        {
            int width = _frameWidth;
            int height = _frameHeight;

            Bitmap image = reusableImage != null && reusableImage.Width == width && reusableImage.Height == height
                ? reusableImage
                : new Bitmap(width, height, PixelFormat.Format32bppRgb);

            MappedSubresource mapSource = _context.Map(_stagingTexture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            BitmapData mapDest = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, image.PixelFormat);
            try
            {
                byte* source = (byte*)mapSource.DataPointer;
                byte* dest = (byte*)mapDest.Scan0;
                int rowBytes = width * 4;

                if (mapSource.RowPitch == mapDest.Stride)
                {
                    Unsafe.CopyBlockUnaligned(dest, source, (uint)(height * mapDest.Stride));
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        Unsafe.CopyBlockUnaligned(dest, source, (uint)rowBytes);
                        source += mapSource.RowPitch;
                        dest += mapDest.Stride;
                    }
                }
            }
            finally
            {
                image.UnlockBits(mapDest);
                _context.Unmap(_stagingTexture, 0);
            }
            return image;
        }

        private static string Hex(int hresult) => "0x" + hresult.ToString("X8");

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            _mipTextureView?.Dispose();
            _mipTexture?.Dispose();
            _stagingTexture?.Dispose();
            _outputDuplication?.Dispose();
            _context?.Dispose();
            _device?.Dispose();
            _desktopFrameLogger?.Dispose();
        }
    }
}
