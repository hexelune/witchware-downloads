// Runtime atlas table. Layouts are accepted by content, extent and format
// together. Tiles outside this list still go through the ordinary game path.
struct WitchFieldEntry {
    uint64_t hash;
    uint16_t w,h;
    uint8_t format,extra;
    uint16_t mips;
    uint32_t offset,size;
};
static_assert(sizeof(WitchFieldEntry)==24);

struct WitchFieldData {
    const uint8_t* packed=nullptr;
    WitchFieldEntry images[512]{};
    uint64_t pageKeys[512]{};
    uint32_t count=0;
    WitchFieldData() {
        auto module=GetModuleHandleW(nullptr);
        auto info=FindResourceW(module,MAKEINTRESOURCEW(503),MAKEINTRESOURCEW(10));
        if(!info)return;
        uint32_t size=SizeofResource(module,info);
        if(size<16)return;
        auto load=LoadResource(module,info);
        auto bytes=load?static_cast<const uint8_t*>(LockResource(load)):nullptr;
        if(!bytes)return;
        uint32_t header[4];
        std::memcpy(header,bytes,sizeof(header));
        uint32_t n=header[1];
        if(header[0]!=0x33444657 || !n || n>std::size(images) || header[2]!=size || header[3])return;
        uint32_t start=16u+n*uint32_t(sizeof(WitchFieldEntry));
        if(start>size)return;
        std::memcpy(images,bytes+16,start-16);
        uint64_t last=0;
        for(uint32_t i=0;i<n;++i){
            const auto& it=images[i];
            if(it.hash<=last || it.offset>start || !it.size || it.size>size-it.offset ||
               it.w<16 || it.h<16 || it.w>512 || it.h>512 ||
               (it.w&(it.w-1)) || (it.h&(it.h-1)) || it.extra>4 || it.extra<1 ||
               (it.format!=2 && it.format!=5 && it.format!=7))return;
            uint32_t side=uint32_t(std::max(it.w,it.h))<<it.extra;
            if(side>1024 || !it.mips || it.mips>11 || (1u<<(it.mips-1))!=side)return;
            if(it.offset==start){
                pageKeys[i]=it.hash;
                start+=it.size;
            }else{
                // Only an earlier full chain with the same physical layout
                // qualifies. No merging on filename or source dimensions.
                for(uint32_t j=0;j<i;++j){
                    const auto& prior=images[j];
                    if(prior.offset==it.offset && prior.size==it.size &&
                       prior.mips==it.mips && prior.format==it.format &&
                       (prior.w<<prior.extra)==(it.w<<it.extra) && (prior.h<<prior.extra)==(it.h<<it.extra)){
                        pageKeys[i]=pageKeys[j];break;
                    }
                }
                if(!pageKeys[i])return;
            }
            last=it.hash;
        }
        if(start==size){packed=bytes;count=n;}
    }
    const WitchFieldEntry* find(uint64_t hash) const {
        auto e=std::lower_bound(images,images+count,hash,[](auto& a,uint64_t b){return a.hash<b;});
        return e!=images+count && e->hash==hash ? e : nullptr;
    }
};
static const WitchFieldData& WitchField() {
    static const WitchFieldData data;
    return data;
}

// Expand RLE into a single, reserved slice of the current upload heap.
// Never read the write-combined memory. No copy commands are recorded until
// every requested level has been decoded and validated.
static bool WitchUploadField(const WitchFieldEntry& entry,ID3D12Resource* target,
                             D3D12_RESOURCE_STATES& state,UINT levels) {
    auto desc=target->GetDesc();
    if(!levels || levels>entry.mips || desc.MipLevels!=levels ||
       desc.Width!=(UINT(entry.w)<<entry.extra) || desc.Height!=(UINT(entry.h)<<entry.extra) ||
       desc.Format!=DXGI_FORMAT_R8G8B8A8_UNORM)return false;
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT fp[11]{};
    UINT64 total=0;
    g.device->GetCopyableFootprints(&desc,0,levels,0,fp,nullptr,nullptr,&total);
    if(!total || total>(6u<<20))return false;
    void* mapped=nullptr;
    auto gpu=Upload(nullptr,total,D3D12_TEXTURE_DATA_PLACEMENT_ALIGNMENT,&mapped);
    if(!gpu || !mapped)return false;
    auto src=WitchField().packed+entry.offset;
    auto end=src+entry.size;
    for(UINT level=0;level<levels;level++){
        const auto& layout=fp[level].Footprint;
        auto rows=static_cast<uint8_t*>(mapped)+fp[level].Offset;
        for(UINT row=0;row<layout.Height;row++){
            auto dst=reinterpret_cast<uint32_t*>(rows+row*layout.RowPitch);
            UINT remaining=layout.Width;
            while(remaining){
                if(end-src<2)return false;
                uint16_t cmd;
                std::memcpy(&cmd,src,2);src+=2;
                UINT n=cmd&0x7fffu;
                if(!n || n>remaining)return false;
                if(cmd&0x8000){
                    if(end-src<4)return false;
                    uint32_t pixel;
                    std::memcpy(&pixel,src,4);src+=4;
                    std::fill_n(dst,n,pixel);
                }else{
                    if(end-src<n*4)return false;
                    std::memcpy(dst,src,4*n);src+=4*n;
                }
                dst+=n;remaining-=n;
            }
        }
    }
    auto* staging=CurrentFrame().upload.Get();
    auto offset=gpu-staging->GetGPUVirtualAddress();
    Transition(target,state,D3D12_RESOURCE_STATE_COPY_DEST);
    for(UINT i=0;i<levels;i++){
        D3D12_TEXTURE_COPY_LOCATION dst={target,D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX};
        dst.SubresourceIndex=i;
        D3D12_TEXTURE_COPY_LOCATION source={staging,D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT};
        source.PlacedFootprint=fp[i];source.PlacedFootprint.Offset+=offset;
        GpuMark(kGpuUpload);
        g.list->CopyTextureRegion(&dst,0,0,0,&source,nullptr);
    }
    Transition(target,state,D3D12_RESOURCE_STATE_ALL_SHADER_RESOURCE);
    if(ww.trace){
        static FILE* proof=std::fopen("WitchWare.field.tsv","wb");
        if(proof){
            std::fprintf(proof,"%llu\t%016llx\t%u\t%u\t%u\t%u\t%u\t%u\t%u\n",
                 (unsigned long long)g.frame_number,(unsigned long long)entry.hash,entry.w,entry.h,
                 entry.format,UINT(desc.Width),UINT(desc.Height),levels,entry.size);
            std::fflush(proof);
        }
    }
    return true;
}
