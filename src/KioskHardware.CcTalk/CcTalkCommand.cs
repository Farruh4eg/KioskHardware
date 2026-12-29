namespace KioskHardware.CcTalk
{
    public enum CcTalkCommand : byte
    {
        ResetDevice = 0x01,
        ResetCoinCounter = 0x7E,
        RequestCoinId = 0xB8,
        ModifyMasterInhibitStatus = 0xE4,
        ReadBufferedCreditOrErrorCodes = 0xE5,
        ModifyInhibitStatus = 0xE7,
        RequestSoftwareRevision = 0xF1,
        RequestProductCode = 0xF4,
        RequestEquipmentCategoryId = 0xF5,
        RequestManufacturerId = 0xF6,
        SimplePoll = 0xFE
    }
}
