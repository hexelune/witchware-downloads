// GPU-only texture reconstruction. Included in the renderer's private
// namespace after the ordinary upload path. That path is always available.
struct WitchImage
{
    uint64_t hash;
    uint16_t w,h;
    uint8_t format,layer,paint,material; // 1 HUD, 2 menu, 3 character/weapon, 4 environment
};
constexpr WitchImage kWitchImages[] = {
#include "witch_textures.inc"
};
struct WitchPage
{
    ComPtr<ID3D12Resource> resource;
    uint64_t frame;
    uint64_t cost;
    uint32_t mips;
    int pool;
    bool field=false;
};

struct WitchPool
{
    ComPtr<ID3D12PipelineState> shader;
    ComPtr<ID3D12RootSignature> root;
    ComPtr<ID3D12Resource> materials;
    std::unordered_map<uint64_t,WitchPage> pages;
    uint64_t bytes[4]{}, frame=UINT64_MAX, pixels=0, spare=0, survey=UINT64_MAX;
    bool attempted=false;
    FILE *trace=nullptr;
};
WitchPool ww;
#include "witch_materials.inl"
#include "witch_orders.inl"
#include "witch_field.inl"

void InitWitchPool()
{
    if(ww.attempted) return;
    ww.attempted=true;
    if(REXCVAR_GET(ww_measure))ww.trace=std::fopen("WitchWare.textures","wb");
    auto code=Compile(kWitchReconstruct,"Build","cs_5_1");
    if(code.empty())return;
    D3D12_DESCRIPTOR_RANGE ranges[2]{};
    D3D12_ROOT_PARAMETER params[4]{};
    for(UINT i=0;i<2;++i){
        ranges[i].RangeType=i==0?D3D12_DESCRIPTOR_RANGE_TYPE_SRV:D3D12_DESCRIPTOR_RANGE_TYPE_UAV;
        ranges[i].NumDescriptors=1;
        ranges[i].OffsetInDescriptorsFromTableStart=0;
        params[i].ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
        params[i].DescriptorTable.NumDescriptorRanges=1;
        params[i].DescriptorTable.pDescriptorRanges=ranges+i;
    }
    params[2].ParameterType=D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS;
    params[2].Constants.Num32BitValues=8;
    D3D12_ROOT_SIGNATURE_DESC rd{};
    params[3].ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV;
    params[3].Descriptor.ShaderRegister=1;
    rd.NumParameters=4;
    rd.pParameters=params;
    ComPtr<ID3DBlob> blob,error;
    if(FAILED(D3D12SerializeRootSignature(&rd,D3D_ROOT_SIGNATURE_VERSION_1,&blob,&error)) ||
       FAILED(g.device->CreateRootSignature(0,blob->GetBufferPointer(),blob->GetBufferSize(),IID_PPV_ARGS(&ww.root))))return;
    D3D12_COMPUTE_PIPELINE_STATE_DESC pso{};
    pso.pRootSignature=ww.root.Get();
    pso.CS={code.data(),code.size()};
    if(FAILED(g.device->CreateComputePipelineState(&pso,IID_PPV_ARGS(&ww.shader))))return;
    bool materials=LoadWitchMaterials();
    NativeLog("WitchWare: texture reconstruction ready, surface layers %s\n",materials?"on":"off");
    if(ww.trace){std::fprintf(ww.trace,"frame\tclass\thash\tw\th\toutputW\toutputH\tlevels\tmaterial\tpoolBytes\n");std::fflush(ww.trace);}
}

// Only hash base-level, unmodified game data. For small packed Xbox textures
// the physical allocation is padded to a tile. Never read beyond the backing
// allocation the renderer has already checked.
void IdentifyWitchTexture(CachedTexture &t)
{
    t.ww_hash=t.ww_shared=0;
    t.ww_paint=false;
    t.ww_material=0;
    t.ww_retry=0;
    const auto &d=t.desc;
    if(d.dimension!=xenos::DataDimension::k2DOrStacked || d.depth_or_array_size!=1 || d.min_level!=0 ||
       !d.base_address || !d.fetch.tiled || d.width<16 || d.width>2048 || d.height<16 || d.height>2048)return;
    const auto format=t.host->unorm;
    const bool field=d.width<=512 && d.height<=512 && REXCVAR_GET(ww_qa_hud)==3;
    const bool rgba=field && format==DXGI_FORMAT_R8G8B8A8_UNORM && d.width==32 && d.height==64 &&
                    unsigned(d.fetch.endianness)==2 && d.fetch.swizzle==0x60a;
    const bool sub32=d.width<32 || d.height<32;
    if((sub32 && !field) || (!rgba && format!=DXGI_FORMAT_BC1_UNORM && format!=DXGI_FORMAT_BC3_UNORM))return;
    const bool bc1=format==DXGI_FORMAT_BC1_UNORM;
    const uint32_t length=rgba?d.width*d.height*4:std::max(128u,d.width)*std::max(128u,d.height)/(bc1?2:1);
    if(length>d.base_size || !IsGuestPhysicalReadable(d.base_address,length))return;
    const auto bytes=rex::Runtime::instance()->memory()->TranslatePhysical(d.base_address);
    uint64_t hash=XXH3_64bits(bytes,length);
    if(field){
        const auto* entry=WitchField().find(hash);
        if(entry && entry->w==d.width && entry->h==d.height && entry->format==(rgba?2:bc1?5:7) &&
           (rgba || (unsigned(d.fetch.endianness)==1 && d.fetch.swizzle==0x688)) &&
           t.mip_levels+entry->extra<=entry->mips){
            t.ww_hash=hash;
            // Keep the original id for verification and resolve the shared
            // key only when the game requests the complete authored chain.
            if(t.mip_levels+entry->extra==entry->mips)
                t.ww_shared=WitchField().pageKeys[entry-WitchField().images];
            t.ww_layer=1;
            return;
        }
    }
    if(sub32 || rgba)return;
    auto it=std::lower_bound(std::begin(kWitchImages),std::end(kWitchImages),hash,
                              [](const WitchImage& a,uint64_t b){return a.hash<b;});
    if(it==std::end(kWitchImages) || it->hash!=hash || it->w!=d.width || it->h!=d.height ||
       it->format!=(bc1?5:7))return;
    int quality=it->layer<=2 ? REXCVAR_GET(ww_qa_hud) : kWitchSceneDetail;
    if(quality<=0)return;
    t.ww_hash=hash;
    t.ww_layer=it->layer;
    t.ww_paint=it->paint!=0;
    t.ww_material=quality==2 ? it->material : 0;
}

void WitchBudget()
{
    if(ww.frame==g.frame_number)return;
    ww.frame=g.frame_number;
    ww.pixels=0;
    // Survey the adapter on a real bind, including cache hits. Misses alone
    // are not periodic and cannot reliably release the previous scene.
    if(ww.survey!=UINT64_MAX && ww.frame-ww.survey<30)return;
    ww.survey=ww.frame;
    DXGI_QUERY_VIDEO_MEMORY_INFO info{};
    ww.spare=UINT64_MAX;
    if(ww_adapter && SUCCEEDED(ww_adapter->QueryVideoMemoryInfo(0,DXGI_MEMORY_SEGMENT_GROUP_LOCAL,&info)))
        ww.spare=info.Budget>info.CurrentUsage?info.Budget-info.CurrentUsage:0;
    // Keep room for dynamic scene targets, especially two independent 4K views.
    const bool tight=ww.spare<(320ull<<20);
    {
        for(auto it=ww.pages.begin();it!=ww.pages.end();){
            auto &page=it->second;
            if(ww.frame-page.frame>(tight?4u:(page.pool==1?120u:240u))){
                ww.bytes[page.pool]-=page.cost;
                DeferRelease(std::move(page.resource));
                it=ww.pages.erase(it);
            }else ++it;
        }
    }
}

WitchPage *WitchTexture(CachedTexture &t)
{
    if(!t.ww_hash || (t.replaced && !t.prompt) || t.ww_retry>g.frame_number)return nullptr;
    WitchBudget();
    const auto cacheKey=t.ww_shared?t.ww_shared:t.ww_hash;
    auto active=ww.pages.find(cacheKey);
    if(active!=ww.pages.end()){
        active->second.frame=g.frame_number;
        return &active->second;
    }
    InitWitchPool();
    if(!ww.shader)return nullptr;
    const auto &d=t.desc;
    const bool ui=t.ww_layer<=2;
    // Main menu art, HUD, characters and level scenery must never starve
    // each other. Keep 320 MiB spare even when below these ceilings.
    const int pool=int(t.ww_layer)-1;
    if(pool<0 || pool>=4)return nullptr;
    const int detail=ui?REXCVAR_GET(ww_qa_hud):kWitchSceneDetail;
    // The paint is a small, reviewed colour sheet that fills the screen in
    // the dealer. Give it four samples per original axis, same as small HUD art.
    const auto* field=t.ww_layer==1 && detail==3?WitchField().find(t.ww_hash):nullptr;
    const UINT extra=field?field->extra:((ui || t.ww_paint) && detail>=2 && std::max(d.width,d.height)<=256?2:1);
    const UINT width=d.width<<extra,height=d.height<<extra;
    const uint64_t pixels=uint64_t(width)*height;
    // One large atlas or a handful of smaller ones per frame. A deferred
    // request simply keeps sampling the original data until it is ready.
    t.ww_retry=g.frame_number+1;
    if(ww.pixels && ww.pixels+pixels>4194304)return nullptr;
    Frame &frame=CurrentFrame();
    const UINT levels=extra+t.mip_levels;
    if(frame.views_used+levels+64>=kViewsPerFrame)return nullptr;
    D3D12_RESOURCE_DESC rd{};
    rd.Dimension=D3D12_RESOURCE_DIMENSION_TEXTURE2D;
    rd.Width=width;rd.Height=height;
    rd.MipLevels=UINT16(levels);
    rd.DepthOrArraySize=1;rd.SampleDesc.Count=1;
    rd.Format=DXGI_FORMAT_R8G8B8A8_UNORM;
    rd.Flags=D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
    const uint64_t cost=g.device->GetResourceAllocationInfo(0,1,&rd).SizeInBytes;
    constexpr uint64_t highMiB[]={120,224,184,320}, lowMiB[]={56,80,80,120};
    const uint64_t limit=(ww_big_gpu?highMiB[pool]:lowMiB[pool])<<20;
    if(cost>limit || ww.spare<cost+(320ull<<20) || ww.bytes[pool]+cost>limit){
        t.ww_retry=g.frame_number+90;
        return nullptr;
    }
    D3D12_HEAP_PROPERTIES heap={D3D12_HEAP_TYPE_DEFAULT};
    ComPtr<ID3D12Resource> result;
    D3D12_RESOURCE_STATES state=D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
    if(FAILED(g.device->CreateCommittedResource(&heap,D3D12_HEAP_FLAG_NONE,&rd,state,nullptr,IID_PPV_ARGS(&result)))){
        t.ww_retry=g.frame_number+300;
        return nullptr;
    }
    ++g.resources_created;
    ww.pixels+=pixels;
    ww.bytes[pool]+=cost;
    ww.spare-=cost;
    UINT material=ww.materials ? t.ww_material : 0;
    const bool drawnField=field && WitchUploadField(*field,result.Get(),state,levels);
    if(field && !drawnField){
        // No commands have been recorded for this page. Reclaim its budget
        // and retry next frame, without caching a temporary low-res version.
        ww.pixels-=pixels;ww.bytes[pool]-=cost;ww.spare+=cost;
        return nullptr;
    }
    const bool drawn=drawnField || (t.ww_layer==1 && detail==3 && width==512 && height==512 &&
        t.host->unorm==DXGI_FORMAT_BC3_UNORM &&
        WitchUploadOrders(t.ww_hash,result.Get(),state,levels));
    if(!drawn){
        auto list=g.list.Get();
        g.bound.valid=false;
        list->SetPipelineState(ww.shader.Get());
        list->SetComputeRootSignature(ww.root.Get());
        list->SetComputeRootShaderResourceView(3,(ww.materials ? ww.materials.Get() : frame.upload.Get())->GetGPUVirtualAddress());
        auto cpu=g.view_heap->GetCPUDescriptorHandleForHeapStart();
        auto gpu=g.view_heap->GetGPUDescriptorHandleForHeapStart();
        uint64_t slot=uint64_t(g.frame_index)*kViewsPerFrame+frame.views_used;
        frame.views_used+=levels+1;
        cpu.ptr+=slot*g.view_size;gpu.ptr+=slot*g.view_size;
        D3D12_SHADER_RESOURCE_VIEW_DESC input{};
        input.Format=t.host->unorm;
        input.ViewDimension=D3D12_SRV_DIMENSION_TEXTURE2D;
        input.Texture2D.MipLevels=t.mip_levels;
        input.Shader4ComponentMapping=D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING;
        Transition(t.resource.Get(),t.state,D3D12_RESOURCE_STATE_ALL_SHADER_RESOURCE);
        g.device->CreateShaderResourceView(t.resource.Get(),&input,cpu);
        list->SetComputeRootDescriptorTable(0,gpu);
        for(UINT i=0;i<levels;i++){
            cpu.ptr+=g.view_size;gpu.ptr+=g.view_size;
            D3D12_UNORDERED_ACCESS_VIEW_DESC view{};
            view.Format=rd.Format;
            view.ViewDimension=D3D12_UAV_DIMENSION_TEXTURE2D;
            view.Texture2D.MipSlice=i;
            g.device->CreateUnorderedAccessView(result.Get(),nullptr,&view,cpu);
            list->SetComputeRootDescriptorTable(1,gpu);
            const UINT srcMip=i<extra?0:i-extra;
            const UINT ow=std::max(width>>i,1u),oh=std::max(height>>i,1u);
            UINT constants[]={std::max(d.width>>srcMip,1u),std::max(d.height>>srcMip,1u),ow,oh,srcMip,
                              t.ww_layer, i<extra?1u<<(extra-i):1u,(UINT(detail)&255u)|(material<<16)};
            list->SetComputeRoot32BitConstants(2,8,constants,0);
            list->Dispatch((ow+7)/8,(oh+7)/8,1);
        }
        Transition(result.Get(),state,D3D12_RESOURCE_STATE_ALL_SHADER_RESOURCE);
    }
    if(ww.trace){
        std::fprintf(ww.trace,"%llu\t%u\t%016llx\t%u\t%u\t%u\t%u\t%u\t%u\t%llu\n",
            (unsigned long long)g.frame_number,t.ww_layer,(unsigned long long)t.ww_hash,d.width,d.height,
            width,height,levels,material,(unsigned long long)ww.bytes[pool]);
        std::fflush(ww.trace);
    }
    t.ww_retry=0;
    return &ww.pages.emplace(cacheKey,WitchPage{std::move(result),g.frame_number,cost,levels,pool,drawnField}).first->second;
}
