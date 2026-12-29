// SPDX-License-Identifier: MIT
// Bank storage only: indices remain global, including the right-eye stride.
// Never split transparent draw order at a storage-bank boundary.
#ifdef GAUSSIANS_VIEW_RW
RWStructuredBuffer<SplatViewData> _SplatViewData;
RWStructuredBuffer<SplatViewData> _SplatViewData1;
RWStructuredBuffer<SplatViewData> _SplatViewData2;
RWStructuredBuffer<SplatViewData> _SplatViewData3;
#else
StructuredBuffer<SplatViewData> _SplatViewData;
StructuredBuffer<SplatViewData> _SplatViewData1;
StructuredBuffer<SplatViewData> _SplatViewData2;
StructuredBuffer<SplatViewData> _SplatViewData3;
#endif
uint _ViewBankCapacity;
SplatViewData ReadSplatView(uint index)
{
    uint bank=index/_ViewBankCapacity, offset=index%_ViewBankCapacity;
    if(bank==0) return _SplatViewData[offset];
    if(bank==1) return _SplatViewData1[offset];
    if(bank==2) return _SplatViewData2[offset];
    return _SplatViewData3[offset];
}
#ifdef GAUSSIANS_VIEW_RW
void WriteSplatView(uint index, SplatViewData value)
{
    uint bank=index/_ViewBankCapacity, offset=index%_ViewBankCapacity;
    if(bank==0) _SplatViewData[offset]=value;
    else if(bank==1) _SplatViewData1[offset]=value;
    else if(bank==2) _SplatViewData2[offset]=value;
    else _SplatViewData3[offset]=value;
}
void RejectSplatView(uint index)
{
    // Rejection only consumes W. Do not rewrite 40/48 bytes of dead attributes.
    uint bank=index/_ViewBankCapacity, offset=index%_ViewBankCapacity;
    if(bank==0) _SplatViewData[offset].pos.w=0;
    else if(bank==1) _SplatViewData1[offset].pos.w=0;
    else if(bank==2) _SplatViewData2[offset].pos.w=0;
    else _SplatViewData3[offset].pos.w=0;
}
#endif
