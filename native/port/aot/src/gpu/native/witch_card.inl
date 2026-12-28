// Keep a single GPU copy of the game's own hints card across the short
// pre-briefing simulation. This runs before any launcher overlay or F1 pass.
// Nothing leaves the GPU. Movies, an ordinary level and a resize release it.
static void WitchOpeningCard(ID3D12Resource *bb, D3D12_RESOURCE_STATES& state, UINT bbIndex)
{
    struct Card {
        ComPtr<ID3D12Resource> image;
        uint32_t ticket=0;
        bool attempted=false,fromShell=false;
        uint64_t w=0;
        UINT h=0;
        DXGI_FORMAT fmt=DXGI_FORMAT_UNKNOWN;
        std::chrono::steady_clock::time_point since;
    };
    static Card slot;
    auto& gate=g_opening;
    if(!gate.cardEligible && !gate.holdCard && !gate.keepCard){
        if(slot.image)DeferRelease(std::move(slot.image));
        slot.attempted=false;
        return;
    }
    if(slot.ticket!=gate.ticket){
        if(!(slot.image && slot.fromShell && gate.armed && slot.ticket+1==gate.ticket &&
             std::chrono::steady_clock::now()-slot.since<std::chrono::seconds(4))){
            if(slot.image)DeferRelease(std::move(slot.image));
            slot=Card{};
        }
        slot.ticket=gate.ticket;
        slot.fromShell=false;
    }
    if(gate.keepCard)return;
    if(!slot.image && !gate.cardEligible)return;
    if(slot.image && gate.cardEligible)return;
    auto rd=bb->GetDesc();
    if(gate.cardEligible){
        if(slot.attempted)return;
        slot.attempted=true;
        slot.fromShell=!gate.armed;
        const uint64_t bytes=rd.Width*rd.Height*4;
        if(rd.Dimension!=D3D12_RESOURCE_DIMENSION_TEXTURE2D || rd.SampleDesc.Count!=1 ||
           rd.MipLevels!=1 || rd.DepthOrArraySize!=1 || bytes>(48ull<<20))return;
        DXGI_QUERY_VIDEO_MEMORY_INFO info{};
        if(ww_adapter && SUCCEEDED(ww_adapter->QueryVideoMemoryInfo(0,DXGI_MEMORY_SEGMENT_GROUP_LOCAL,&info)) &&
           info.CurrentUsage+bytes+(320ull<<20)>info.Budget)return;
        rd.Flags=D3D12_RESOURCE_FLAG_NONE;
        rd.Layout=D3D12_TEXTURE_LAYOUT_UNKNOWN;
        rd.Alignment=0;
        D3D12_HEAP_PROPERTIES heap={D3D12_HEAP_TYPE_DEFAULT};
        D3D12_RESOURCE_STATES target=D3D12_RESOURCE_STATE_COPY_DEST;
        if(FAILED(g.device->CreateCommittedResource(&heap,D3D12_HEAP_FLAG_NONE,&rd,target,nullptr,
                                                   IID_PPV_ARGS(&slot.image))))return;
        ++g.resources_created;
        slot.w=rd.Width;slot.h=rd.Height;slot.fmt=rd.Format;
        Transition(bb,state,D3D12_RESOURCE_STATE_COPY_SOURCE);
        g.list->CopyResource(slot.image.Get(),bb);
        Transition(slot.image.Get(),target,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Transition(bb,state,D3D12_RESOURCE_STATE_RENDER_TARGET);
        slot.since=std::chrono::steady_clock::now();
        return;
    }
    if(!slot.image || !gate.holdCard)return;
    if(slot.w!=rd.Width || slot.h!=rd.Height || slot.fmt!=rd.Format){
        DeferRelease(std::move(slot.image));
        return;
    }
    Transition(bb,state,D3D12_RESOURCE_STATE_COPY_DEST);
    g.list->CopyResource(bb,slot.image.Get());
    Transition(bb,state,D3D12_RESOURCE_STATE_RENDER_TARGET);
    // Indeterminate activity, not a percent. Leave the tutorial text unobstructed.
    float age=std::chrono::duration<float>(std::chrono::steady_clock::now()-slot.since).count();
    LONG w=LONG(slot.w),h=LONG(slot.h),unit=std::max(2L,h/340),len=std::max(6L,w/7);
    LONG x=LONG((w-len)*(.5f-.5f*std::cos(age*3.1f)));
    D3D12_RECT bed={0,h-unit,w,h},shine={x,h-unit,x+len,h};
    const float ground[4]={.15f,.12f,.22f,1.f},mark[4]={1.f,.39f,.64f,1.f};
    g.list->ClearRenderTargetView(g.backbuffer_rtv[bbIndex],ground,1,&bed);
    g.list->ClearRenderTargetView(g.backbuffer_rtv[bbIndex],mark,1,&shine);
}
