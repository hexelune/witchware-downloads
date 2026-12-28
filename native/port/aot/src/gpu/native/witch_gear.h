#pragma once
// Material regions on the original EU equipment sheets. Coordinates are in a
// 512-square design grid, independent of resolution. Only masks are generated
// here. There are no game pixels, normal maps, or identifiers in the masks.
// Any other revision falls through the original colour-sheet hash check.
namespace WitchGear {
    constexpr unsigned Side=128, Area=Side*Side, MaskCount=10;
    constexpr unsigned GrainBytes=128*128+512*512+256*256+512*512;
    constexpr unsigned BufferBytes=GrainBytes+Area*MaskCount;
    enum Band : uint8_t { Original=0, Cloth=1, Steel=2, Leather=3 };
    struct Point {int x,y;};
    struct Map {
        uint8_t data[Area]{};
        void fill(Band value) { std::fill_n(data,Area,uint8_t(value)); }
        void patch(Band b,std::initializer_list<Point> outline) {
            if(outline.size()<3 || outline.size()>32)return;
            for(int y=0;y<int(Side);++y) {
                float sy=float(4*y+2), cut[32];
                int n=0;
                Point a=*(outline.end()-1);
                for(Point p:outline) {
                    if((a.y>sy)!=(p.y>sy))
                        cut[n++]=float(a.x)+(sy-float(a.y))*float(p.x-a.x)/float(p.y-a.y);
                    a=p;
                }
                std::sort(cut,cut+n);
                for(int i=1;i<n;i+=2) {
                    int x0=std::max(0,int(std::ceil((cut[i-1]-2)*.25f)));
                    int x1=std::min(int(Side),int(std::ceil((cut[i]-2)*.25f)));
                    for(int x=x0;x<x1;++x)data[unsigned(y)*Side+x]=uint8_t(b);
                }
            }
        }
        void box(Band b,int l,int t,int r,int d) {patch(b,{{l,t},{r,t},{r,d},{l,d}});}
        void append(std::vector<uint8_t>& out) const {
            // Suppress added grain at uncertain UV seams. A 5x5 tent leaves
            // the interior untouched. The surface index occupies two bits.
            for(int y=0;y<int(Side);++y)for(int x=0;x<int(Side);++x) {
                const auto band=data[y*Side+x];
                unsigned weight=0;
                if(band) for(int j=-2;j<=2;++j) for(int i=-2;i<=2;++i) {
                    const int u=std::clamp(x+i,0,int(Side)-1), v=std::clamp(y+j,0,int(Side)-1);
                    if(data[v*Side+u]==band) weight+=(3-std::abs(i))*(3-std::abs(j));
                }
                // Weight range 0..81. Fade from half coverage to full.
                unsigned gain=weight<=40 ? 0u : ((weight-40u)*63u+20u)/41u;
                out.push_back(uint8_t((band<<6)|gain));
            }
        }
    };
    inline void append(std::vector<uint8_t>& out) {
        Map m;
        // 5. Rios, 1993. The lower right contains the boot, glove and
        // helmet accessories. Leave the patch, label and insignia alone.
        m.fill(Cloth);
        m.patch(Leather,{{216,445},{245,395},{341,415},{352,487},{262,512}});
        m.patch(Leather,{{290,355},{333,327},{394,362},{381,416},{299,404}});
        m.patch(Leather,{{165,175},{248,145},{288,181},{285,210},{194,230}});
        m.patch(Leather,{{8,222},{53,211},{107,253},{155,261},{221,252},{269,223},{301,243},
                          {293,259},{262,242},{226,271},{149,284},{87,262},{52,228},{8,239}});
        m.patch(Leather,{{374,232},{439,295},{482,339},{512,401},{512,467},{465,512},{418,512},
                         {434,374},{408,349},{368,350}});
        m.box(Steel,216,248,238,269); m.box(Steel,151,391,206,447);
        m.box(Steel,455,10,511,79); m.box(Steel,0,166,52,224);
        m.box(Original,387,383,428,413); m.box(Original,133,326,195,388);
        m.box(Original,407,217,433,248);
        m.append(out);
        // 6. Salem, 1993. Suppress weave across the shoulders' insignia.
        m.fill(Cloth);
        m.box(Leather,0,0,53,107);m.box(Leather,49,222,158,312);
        m.patch(Leather,{{350,306},{420,257},{512,324},{512,512},{377,512},{395,396},{363,360}});
        m.patch(Steel,{{126,98},{179,87},{211,115},{191,163},{146,172}});
        m.box(Steel,94,398,159,459);m.box(Steel,216,103,238,129);
        m.box(Original,379,163,420,206);m.box(Original,5,243,48,270);
        m.append(out);
        // 7. Rios, modern kit. Scuffed metal plates, leather at the belt
        // and knees, ballistic cloth and webbing across the centre.
        m.fill(Cloth);
        m.patch(Steel,{{0,0},{111,0},{94,64},{26,166},{0,163}});
        m.patch(Steel,{{323,0},{391,0},{382,44},{415,84},{429,135},{313,96}});
        m.box(Steel,146,101,267,203);m.box(Steel,408,104,475,157);
        m.box(Steel,198,276,258,345);m.box(Steel,441,247,509,324);
        m.patch(Leather,{{0,338},{80,366},{41,491},{0,510}});
        m.patch(Leather,{{126,261},{201,260},{212,379},{175,393},{126,374}});
        m.box(Leather,410,330,512,408);
        m.box(Leather,252,407,512,512);m.box(Steel,268,450,347,505);
        m.box(Steel,392,453,484,511);m.box(Original,10,387,35,426);
        m.append(out);
        // 8. Salem, modern kit. Avoid embroidery on the left chest and
        // preserve the writing on the utility pouch.
        m.fill(Cloth);
        m.patch(Leather,{{0,250},{71,250},{133,325},{115,512},{0,512}});
        m.patch(Leather,{{93,487},{145,410},{259,444},{258,512},{94,512}});
        m.patch(Leather,{{71,0},{107,0},{165,163},{145,171},{104,94},{66,245},{32,240},{78,94}});
        m.box(Leather,453,321,512,447);
        m.box(Steel,63,290,117,356);m.box(Steel,69,418,118,472);
        m.box(Steel,209,211,274,265);m.box(Steel,229,358,290,425);
        m.box(Steel,144,90,176,120);m.box(Steel,374,83,404,120);
        m.box(Original,13,48,91,105);m.box(Original,480,359,503,412);
        m.append(out);
        // 9. Gutierrez. His uniform also contains eye and mouth islands.
        // Leave those islands, the radio's display and skin regions original.
        m.fill(Original);
        m.patch(Cloth,{{0,0},{166,0},{182,188},{45,202},{0,190}});
        m.patch(Cloth,{{0,234},{98,175},{188,218},{283,179},{362,233},{420,416},
                       {290,466},{213,371},{103,457},{5,418}});
        m.patch(Cloth,{{403,279},{472,265},{506,394},{484,501},{441,501}});
        m.patch(Leather,{{275,116},{349,90},{450,147},{421,266},{353,252}});
        m.box(Leather,444,104,512,274);m.box(Steel,458,136,502,179);
        m.box(Steel,92,370,139,407);m.box(Original,104,75,171,125);
        m.append(out);
        // 10. Smiley. Retain the insignia and face paint as supplied.
        m.fill(Cloth);m.box(Steel,225,0,335,88);
        m.box(Leather,421,314,512,466);m.box(Leather,0,12,56,177);
        m.patch(Leather,{{360,55},{494,20},{512,140},{456,187},{385,159}});
        m.box(Leather,255,194,302,291);
        m.box(Original,68,254,103,299);m.box(Original,3,331,81,433);
        m.append(out);
        // 11. Heavy shoulder. Padding and straps, then the dark bolts.
        m.fill(Leather);m.box(Steel,191,104,280,174);m.box(Steel,182,214,309,312);
        m.box(Steel,0,245,80,369);m.box(Steel,391,254,512,367);
        m.box(Steel,66,388,160,509);m.box(Steel,330,383,424,495);
        m.box(Original,210,239,276,280);
        m.append(out);
        // 12. SSC vest. The straps stay leather. Reserve the plates and
        // small fasteners for the steel finish.
        m.fill(Leather);
        for(int y:{84,226,388}) {
            m.box(Steel,224,y-14,368,y+(y==226?100:67));
            m.box(Steel,73,y-5,115,y+53);m.box(Steel,385,y-26,430,y+26);
        }
        m.append(out);
        // 13. US helmet cover, untouched insignia. Lower the detail over
        // its fabric because its 512px map covers a smaller area.
        m.fill(Original);
        m.patch(Cloth,{{0,269},{50,184},{155,136},{271,156},{350,228},{394,330},
                       {363,439},{243,512},{121,496},{23,432}});
        m.box(Original,307,345,368,419);
        m.box(Leather,202,0,512,130);
        m.append(out);
        // 14. Salem's patrol cap, including the unit insignia and eyelets.
        m.fill(Cloth);m.box(Original,205,381,308,458);
        m.box(Original,101,176,174,327);m.box(Original,350,181,429,333);
        m.append(out);
    }
}
