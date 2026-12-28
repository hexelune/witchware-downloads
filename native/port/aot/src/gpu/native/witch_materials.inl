// WitchWare. The only bitmap here is our four-surface grayscale atlas, compiled
// into the Windows resource table. Game colours and artist-authored UVs always
// come from the user's loaded texture. No disk cache, shader readbacks or I/O.
// Keep WIC lifetime inside the thread's optional COM scope.
static bool ReadWitchAtlas(std::vector<uint8_t>& image, UINT& width)
{
    auto mod = GetModuleHandleW(nullptr);
    auto info = FindResourceW(mod, MAKEINTRESOURCEW(501), MAKEINTRESOURCEW(10));
    if (!info) return false;
    auto res = LoadResource(mod, info);
    if (!res) return false;
    auto bytes = static_cast<BYTE*>(LockResource(res));
    auto count = SizeofResource(mod, info);
    if (!bytes || count == 0 || count > 8u*1024u*1024u) return false;
    ComPtr<IWICImagingFactory> factory;
    ComPtr<IWICStream> stream;
    ComPtr<IWICBitmapDecoder> decoder;
    ComPtr<IWICBitmapFrameDecode> frame;
    ComPtr<IWICFormatConverter> gray;
    UINT height = 0;
    if (FAILED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&factory))) ||
        FAILED(factory->CreateStream(&stream)) ||
        FAILED(stream->InitializeFromMemory(bytes, count)) ||
        FAILED(factory->CreateDecoderFromStream(stream.Get(), nullptr, WICDecodeMetadataCacheOnLoad, &decoder)) ||
        FAILED(decoder->GetFrame(0,&frame)) ||
        FAILED(frame->GetSize(&width,&height)) || width!=height || width!=1254 ||
        FAILED(factory->CreateFormatConverter(&gray)) ||
        FAILED(gray->Initialize(frame.Get(), GUID_WICPixelFormat8bppGray, WICBitmapDitherTypeNone,
                                nullptr,0.0,WICBitmapPaletteTypeCustom))) return false;
    image.resize(size_t(width)*height);
    return SUCCEEDED(gray->CopyPixels(nullptr, width, UINT(image.size()), image.data()));
}

#include "witch_gear.h"

static std::vector<uint8_t> WitchDetailBands()
{
    std::vector<uint8_t> source;
    UINT pitch = 0;
    HRESULT scope = CoInitializeEx(nullptr,COINIT_MULTITHREADED);
    const bool ready = ReadWitchAtlas(source,pitch);
    if (SUCCEEDED(scope)) CoUninitialize();
    if (!ready) return {};
    // The lobes of the cloth weave measure about 16px in the master scan.
    // Box integrate to four destination texels, leather to half scale. Keep
    // metal hairlines and concrete pores at full sampling density. Each band
    // is a single byte with neutral value 128. No large-scale light is baked in.
    std::vector<uint8_t> packed;
    packed.reserve(WitchGear::BufferBytes);
    for (unsigned k=0;k<4;++k) {
        const int stride=k==0?4:k==2?2:1, side=512/stride;
        const int sx=int((pitch/2-512)/2 + (k&1)*(pitch/2));
        const int sy=int((pitch/2-512)/2 + (k>>1)*(pitch/2));
        std::vector<float> signal(side*side), temp(side*side), band(side*side);
        for(int y=0;y<side;++y)for(int x=0;x<side;++x) {
            unsigned sum=0;
            for(int j=0;j<stride;++j)for(int i=0;i<stride;++i)
                sum+=source[(sy+y*stride+j)*pitch+sx+x*stride+i];
            signal[y*side+x]=float(sum)/(stride*stride);
        }
        // Remove a separable low-frequency envelope. Use reflected ends, as
        // in the shader. That also avoids single-texel seams on both axes.
        auto reflect=[side](int a){return a<0?-1-a:(a>=side?2*side-a-1:a);};
        auto low=[](float a,float b,float c,float d,float e){return (a+4*b+6*c+4*d+e)*(1.f/16.f);};
        for(int y=0;y<side;++y)for(int x=0;x<side;++x) {
            auto f=[&](int i){return signal[y*side+reflect(x+i)];};
            temp[y*side+x]=low(f(-2),f(-1),f(0),f(1),f(2));
        }
        double ss=0;
        for(int y=0;y<side;++y)for(int x=0;x<side;++x) {
            auto f=[&](int i){return temp[reflect(y+i)*side+x];};
            float r=signal[y*side+x]-low(f(-2),f(-1),f(0),f(1),f(2));
            band[y*side+x]=r;
            ss+=r*r;
        }
        float stddev=std::sqrt(float(ss/band.size()));
        if (!(stddev>0.25f))return {};
        const float gain=44.f/stddev;
        double mean=0;
        for(float v:band)mean+=std::clamp(v*gain,-126.f,126.f);
        float bias=float(mean/band.size());
        for(float v:band)packed.push_back(uint8_t(std::clamp(128.5f+v*gain-bias,1.f,255.f)));
        if(ww.trace) NativeLog("WitchWare: surface %u, %dx%d, RMS %.3f\n",k+1,side,side,double(stddev));
    }
    if(packed.size()!=WitchGear::GrainBytes)return {};
    WitchGear::append(packed);
    if(ww.trace) NativeLog("WitchWare: %u equipment maps, %zu bytes total\n",WitchGear::MaskCount,packed.size());
    return packed;
}

static bool LoadWitchMaterials()
{
    if(ww.trace && REXCVAR_GET(ww_plain_materials))return false;
    auto values=WitchDetailBands();
    if(values.size()!=WitchGear::BufferBytes)return false;
    D3D12_HEAP_PROPERTIES heap={D3D12_HEAP_TYPE_DEFAULT};
    D3D12_RESOURCE_DESC desc{};
    desc.Dimension=D3D12_RESOURCE_DIMENSION_BUFFER;
    desc.Width=values.size();desc.Height=1;desc.DepthOrArraySize=1;desc.MipLevels=1;
    desc.SampleDesc.Count=1;desc.Layout=D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    D3D12_RESOURCE_STATES state=D3D12_RESOURCE_STATE_COPY_DEST;
    ComPtr<ID3D12Resource> buffer;
    if(FAILED(g.device->CreateCommittedResource(&heap,D3D12_HEAP_FLAG_NONE,&desc,state,nullptr,IID_PPV_ARGS(&buffer))))return false;
    auto offset=Upload(values.data(),values.size(),256);
    if(!offset)return false;
    auto *frame=CurrentFrame().upload.Get();
    g.list->CopyBufferRegion(buffer.Get(),0,frame,offset-frame->GetGPUVirtualAddress(),values.size());
    Transition(buffer.Get(),state,D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
    ++g.resources_created;
    ww.materials=std::move(buffer);
    return true;
}
