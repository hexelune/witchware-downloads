
static std::vector<uint8_t> ReadMip(const Package &pkg, size_t to)
{
    uint32_t flags=pkg.U(to),bytes=pkg.U(to+8),offset=pkg.U(to+12);
    if (!bytes || bytes>33554432 || size_t(offset)+bytes>pkg.d.size() || (flags&1))return {};
    if (flags & 0x10) {
        size_t begin=offset,header=begin+16;
        uint32_t total=pkg.U(begin+12);
        if (!total||total>33554432) return {};
        std::vector<std::pair<uint32_t,uint32_t>> blocks;
        for(size_t sum=0;sum<total && blocks.size()<512;header+=8){
            blocks.push_back({pkg.U(header),pkg.U(header+4)});
            sum+=blocks.back().second;
        }
        size_t at=header,written=0;
        std::vector<uint8_t> raw(total);
        for (auto [cs,us] : blocks){
            if (at+cs>pkg.d.size() || written+us>total ||
                !Lzo1xDecompress(pkg.d.data()+at,cs,raw.data()+written,us))return {};
            at+=cs;written+=us;
        }
        if(written!=total)return {};
        return raw;
    }
    if (!flags) return std::vector<uint8_t>(pkg.d.begin()+offset,pkg.d.begin()+offset+bytes);
    return {};
}
int wmain(int argc, wchar_t**argv){
    if (argc!=2)return 2;
    for (const auto &f:fs::directory_iterator(argv[1])){
        if(f.path().extension()!=".xxx" || f.file_size()<32*1024 || f.file_size()>192*1024*1024)continue;
        std::string file=f.path().stem().string();
        if(file.find("_LOC_")!=std::string::npos)continue;
        Package pkg;
        if(!pkg.Open(f.path()))continue;
        for(auto &e:pkg.exports){
            if (pkg.ClassOf(e)!="Texture2D")continue;
            std::map<std::string,Package::Prop> props;
            size_t pos=size_t(e.offset)+4;
            if(!pkg.Props(pos,props)||!props.count("SizeX")||!props.count("SizeY"))continue;
            auto value=[&](const std::string&k){
                if (!props.count(k))return -1;
                auto p=props[k];
                if(p.type=="BoolProperty") return int(pkg.d[p.offset-1]);
                if(p.offset>=pkg.d.size())return -1;
                return p.size==4?int(pkg.U(p.offset)):int(pkg.d[p.offset]);
            };
            int w=value("SizeX"),h=value("SizeY");
            if(w<16||h<16||w>4096||h>4096)continue;
            pos+=16;
            int mips=pkg.I(pos);
            pos+=4;
            if(mips<1||mips>16)continue;
            for (int level=0;level<mips && level<5 && w>=32 && h>=32;level++) {
                if(pos+16>pkg.d.size())break;
                size_t start=pkg.U(pos+12),size=pkg.U(pos+8);
                uint32_t flags=pkg.U(pos);
                auto raw=ReadMip(pkg,pos);
                size_t len=raw.size();
                if (len>0)
                    std::printf("%s\t%s\t%d\t%d\t%d\t%d\t%d\t%d\t%d\t%zu\t%016llx\t%u\t%zu\t%zu\n",
                        file.c_str(),e.name.c_str(),value("Format"),value("SRGB"),value("LODGroup"),value("CompressionSettings"),
                        w,h,level,len,(unsigned long long)XXH3_64bits(raw.data(),len),flags,start,size);
                size_t next=pos+16;
                if(start==next && start+size<=pkg.d.size())next+=size;
                if(pkg.I(next)!=w||pkg.I(next+4)!=h)break;
                pos=next+8;
                w/=2;h/=2;
            }
        }
    }
}
