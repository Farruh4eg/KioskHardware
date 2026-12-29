using System;

namespace KioskHardware.EscPos
{
    public sealed class EscPosPrinterOptions
    {
        public TimeSpan StatusReadTimeout { get; set; } = TimeSpan.FromMilliseconds(1000);
        public bool QueryVkp80PresenterStatus { get; set; } = false;
    }

    public sealed class EscPosPrinterStatus
    {
        public bool IsOnline { get; }
        public bool IsCoverOpen { get; }
        public bool IsPaperNearEnd { get; }
        public bool IsPaperOut { get; }
        public bool HasCutterError { get; }
        public bool HasPaperJamOrUnrecoverableError { get; }
        public bool HasRecoverableError { get; }
        public bool? IsTicketInPresenter { get; }

        public bool IsReady =>
            IsOnline &&
            !IsCoverOpen &&
            !IsPaperOut &&
            !HasCutterError &&
            !HasPaperJamOrUnrecoverableError;

        public byte? RawPrinterStatus { get; }
        public byte? RawOfflineStatus { get; }
        public byte? RawErrorStatus { get; }
        public byte? RawPaperSensorStatus { get; }
        public byte[]? RawVkp80FullStatus { get; }

        public EscPosPrinterStatus(
            bool isOnline,
            bool isCoverOpen,
            bool isPaperNearEnd,
            bool isPaperOut,
            bool hasCutterError,
            bool hasPaperJamOrUnrecoverableError,
            bool hasRecoverableError,
            bool? isTicketInPresenter = null,
            byte? rawPrinterStatus = null,
            byte? rawOfflineStatus = null,
            byte? rawErrorStatus = null,
            byte? rawPaperSensorStatus = null,
            byte[]? rawVkp80FullStatus = null)
        {
            IsOnline = isOnline;
            IsCoverOpen = isCoverOpen;
            IsPaperNearEnd = isPaperNearEnd;
            IsPaperOut = isPaperOut;
            HasCutterError = hasCutterError;
            HasPaperJamOrUnrecoverableError = hasPaperJamOrUnrecoverableError;
            HasRecoverableError = hasRecoverableError;
            IsTicketInPresenter = isTicketInPresenter;
            RawPrinterStatus = rawPrinterStatus;
            RawOfflineStatus = rawOfflineStatus;
            RawErrorStatus = rawErrorStatus;
            RawPaperSensorStatus = rawPaperSensorStatus;
            RawVkp80FullStatus = rawVkp80FullStatus;
        }
    }

    public static class EscPosStatusParser
    {
        /// <summary>
        /// Parses standard ESC/POS real-time status bytes returned by DLE EOT 1..4.
        /// </summary>
        public static EscPosPrinterStatus ParseStandardDleEot(
            byte printerStatus,
            byte offlineStatus,
            byte errorStatus,
            byte paperSensorStatus,
            bool? isTicketInPresenter = null,
            byte[]? rawVkp80FullStatus = null)
        {
            var isOffline = (printerStatus & 0x08) != 0;
            var isCoverOpen = (offlineStatus & 0x04) != 0;
            var isPaperEndStop = (offlineStatus & 0x20) != 0;

            var hasCutterError = (errorStatus & 0x08) != 0;
            var hasUnrecoverable = (errorStatus & 0x20) != 0;
            var hasRecoverable = (errorStatus & 0x40) != 0;

            var isPaperNearEnd = (paperSensorStatus & 0x0C) != 0;
            var isPaperOut = isPaperEndStop || (paperSensorStatus & 0x60) != 0;

            return new EscPosPrinterStatus(
                isOnline: !isOffline,
                isCoverOpen: isCoverOpen,
                isPaperNearEnd: isPaperNearEnd,
                isPaperOut: isPaperOut,
                hasCutterError: hasCutterError,
                hasPaperJamOrUnrecoverableError: hasUnrecoverable,
                hasRecoverableError: hasRecoverable,
                isTicketInPresenter: isTicketInPresenter,
                rawPrinterStatus: printerStatus,
                rawOfflineStatus: offlineStatus,
                rawErrorStatus: errorStatus,
                rawPaperSensorStatus: paperSensorStatus,
                rawVkp80FullStatus: rawVkp80FullStatus);
        }

        /// <summary>
        /// Parses the 6-byte full status response returned by Custom VKP80II on DLE EOT 20 (0x10 0x04 0x14):
        /// [0x10, 0x0F, paperStatus, userStatus, recoverableError, unrecoverableError].
        /// </summary>
        public static EscPosPrinterStatus ParseVkp80FullStatus(ReadOnlySpan<byte> status6)
        {
            if (status6.Length < 6)
                throw new ArgumentException($"VKP80II full status requires 6 bytes (received {status6.Length}).", nameof(status6));

            if (status6[0] != 0x10 || status6[1] != 0x0F)
                throw new ArgumentException($"Invalid VKP80II full status header: 0x{status6[0]:X2} 0x{status6[1]:X2} (expected 0x10 0x0F).", nameof(status6));

            var paperByte = status6[2];
            var userByte = status6[3];
            var recoverableByte = status6[4];
            var unrecoverableByte = status6[5];

            var isPaperOut = (paperByte & 0x01) != 0 || (paperByte & 0x40) != 0;
            var isPaperNearEnd = (paperByte & 0x04) != 0;
            var isTicketInPresenter = (paperByte & 0x20) != 0;
            var isCoverOpen = (userByte & 0x01) != 0;
            var hasRecoverable = recoverableByte != 0;
            var hasCutterError = (unrecoverableByte & 0x01) != 0;
            var hasUnrecoverable = unrecoverableByte != 0;

            return new EscPosPrinterStatus(
                isOnline: !isCoverOpen && !hasUnrecoverable,
                isCoverOpen: isCoverOpen,
                isPaperNearEnd: isPaperNearEnd,
                isPaperOut: isPaperOut,
                hasCutterError: hasCutterError,
                hasPaperJamOrUnrecoverableError: hasUnrecoverable,
                hasRecoverableError: hasRecoverable,
                isTicketInPresenter: isTicketInPresenter,
                rawVkp80FullStatus: status6.ToArray());
        }
    }
}
