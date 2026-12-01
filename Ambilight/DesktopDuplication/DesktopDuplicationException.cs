using System;

namespace Ambilight.DesktopDuplication
{
    public class DesktopDuplicationException : Exception
    {
        public DesktopDuplicationException(string message)
            : base(message) { }

        public DesktopDuplicationException(string message, Exception innerException)
            : base(message, innerException) { }

        /// <param name="hresult">Error code returned by DXGI / Direct3D (available as <see cref="Exception.HResult"/>).</param>
        public DesktopDuplicationException(string message, int hresult, Exception innerException = null)
            : base(message, innerException)
        {
            HResult = hresult;
        }
    }
}
