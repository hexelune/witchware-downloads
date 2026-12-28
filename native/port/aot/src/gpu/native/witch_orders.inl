// Hand-drawn command wheel for every preset. Keep the two original UE3 texture IDs,
// UVs, draw order, colour modulation (orders/stance), visibility and animation.
// The resource contains independent straight-alpha mip chains baked from
// build/WitchOrders.cs. The original source and its game data stay untouched.
// The existing reconstruction is the fallback whenever an assumption fails.
static bool WitchUploadOrders(uint64_t hash, ID3D12Resource* target,
                              D3D12_RESOURCE_STATES& state, UINT levels) {
    constexpr uint64_t symbols = 0xa24678a37578e274ULL; // 00_hud / wheel_orders_icons_gray
    constexpr uint64_t bezel   = 0x8d5619c874519a03ULL; // 00_hud / wheel_bg
    constexpr UINT bytes = 4*(512*512 + 256*256 + 128*128);
    if ((hash!=symbols && hash!=bezel) || levels!=3) return false;
    auto module=GetModuleHandleW(nullptr);
    auto info=FindResourceW(module,MAKEINTRESOURCEW(502),MAKEINTRESOURCEW(10));
    if(!info || SizeofResource(module,info)!=bytes*2) return false;
    auto resource=LoadResource(module,info);
    auto data=resource?static_cast<const uint8_t*>(LockResource(resource)):nullptr;
    if(!data) return false;
    data+=hash==symbols?0:bytes;

    // All three row pitches are multiples of 256. The three top-level
    // offsets are multiples of D3D12_TEXTURE_DATA_PLACEMENT_ALIGNMENT.
    // Upload atomically: a full frame heap must never cause a mid-frame wait.
    auto gpu=Upload(data,bytes,D3D12_TEXTURE_DATA_PLACEMENT_ALIGNMENT);
    if(!gpu)return false;
    auto* staging=CurrentFrame().upload.Get();
    UINT64 offset=gpu-staging->GetGPUVirtualAddress();
    Transition(target,state,D3D12_RESOURCE_STATE_COPY_DEST);
    for(UINT level=0;level<levels;++level){
        UINT side=512u>>level;
        D3D12_TEXTURE_COPY_LOCATION dst={target,D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX};
        dst.SubresourceIndex=level;
        D3D12_TEXTURE_COPY_LOCATION src={staging,D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT};
        src.PlacedFootprint.Offset=offset;
        src.PlacedFootprint.Footprint={DXGI_FORMAT_R8G8B8A8_UNORM,side,side,1,side*4};
        GpuMark(kGpuUpload);
        g.list->CopyTextureRegion(&dst,0,0,0,&src,nullptr);
        offset+=side*side*4;
    }
    Transition(target,state,D3D12_RESOURCE_STATE_ALL_SHADER_RESOURCE);
    if(ww.trace){
        static FILE* proof=std::fopen("WitchWare.orders.tsv","wb");
        if(proof) {
            std::fprintf(proof,"%llu\t%016llx\t%u\t%u\t%016llx\n",
                (unsigned long long)g.frame_number,(unsigned long long)hash,
                levels,bytes,(unsigned long long)XXH3_64bits(data,bytes));
            std::fflush(proof);
        }
    }
    return true;
}
