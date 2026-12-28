using HomeDeskGo.Contracts.Common.Enums;

namespace HomeDeskGo.Backend.Common.Entities;

public interface IRecordState
{
    public RecordState RecordState { get; set; }
    public string? RecordStateRemarks { get; set; }
}
