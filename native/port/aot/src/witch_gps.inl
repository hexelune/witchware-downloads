// Fit the two lines attached to a projected GPS marker into its own Canvas.
// Scope the hooks to the tile and two labels emitted by this build's
// AO2HudDataManager::RenderVisibleGPSInfo. Never write to the manager, a
// tracked actor or a texture. Restore the Canvas cursor after every draw.
// Guest fields follow the same UE3 build as the REX call sites.
// Canvas 60 is Font, 80/84 ClipX/Y, 88/92 CurX/Y.
// HudDataManager 60 is GPSTypeToSizeCntr with a 32-byte stride.
// Labels and the wheel use logical Canvas units at every output resolution.
#include <bit>
#include <cmath>
#include <cstring>
#include <algorithm>
#include <rex/ppc.h>

namespace ao2::gps_labels
{
  // The draw list lives only for this call and belongs to one camera.
  struct Labels
  {
    uint32_t canvas = 0, list = 0, count = 0, sizes = 0, types = 0, index = 0;
    float anchor = 0, end = 0, left = 0, dy = 0;
    float dxIcon = 0, dyIcon = 0;
    bool flip = false;
  };
  static thread_local Labels* active = nullptr;

  static uint32_t read(const uint8_t* mem, uint32_t p)
  {
    uint32_t v;
    std::memcpy(&v, mem + p, 4);
    return std::byteswap(v);
  }
  static float number(const uint8_t* mem, uint32_t p)
  {
    return std::bit_cast<float>(read(mem, p));
  }
  static void put(uint8_t* mem, uint32_t p, uint32_t bits)
  {
    uint32_t v = std::byteswap(bits);
    std::memcpy(mem + p, &v, 4);
  }

  // This Canvas function draws the single-byte HUD font at scale 1. Its
  // advance is the sum of FFontCharacter.USize, not the upscaled atlas width.
  static float measure(const uint8_t* mem, uint32_t font, uint32_t str)
  {
    if (!font || !str)
      return 0;
    const auto chars = read(mem, font + 60), count = read(mem, font + 64);
    const auto data = read(mem, str), size = read(mem, str + 4);
    if (!chars || count != 256 || read(mem, font + 104) || !data || size < 2 || size > 128)
      return 0;
    uint32_t w = 0;
    for (uint32_t i = 0; i + 1 < size && mem[data + i]; ++i)
    {
      const auto step = read(mem, chars + 20u * mem[data + i] + 8);
      if (step > 128)
        return 0;
      w += step;
    }
    return float(w);
  }

  struct Tile
  {
    float x, y, w, h;
  };
  static bool marker(const uint8_t* mem, const Labels& l, uint32_t index, Tile& out)
  {
    if (index >= l.count)
      return false;
    const auto item = read(mem, l.list + 4 * index);
    if (!item)
      return false;
    const auto type = mem[item + 12];
    if (type >= l.types)
      return false;
    const auto info = l.sizes + 32 * type;
    out = {number(mem, item + 44), number(mem, item + 48), number(mem, info + 16), number(mem, info + 20)};
    return std::isfinite(out.x) && std::isfinite(out.y) &&
           out.w > 0 && out.w <= 256 && out.h > 0 && out.h <= 256;
  }

  static void place(const uint8_t* mem, Labels& l, float x, float y, float w)
  {
    l.flip = false;
    l.dy = 0;
    const auto i = l.index++;
    const float clip = number(mem, l.canvas + 80), height = number(mem, l.canvas + 84);
    // Allow room for the distance, including the unit and the outline.
    const float width = std::max(108.0f, w + 5);
    // A raised ladder in a co-op prompt shares its right side with the
    // "step up" call and the blue teammate marker. Keep both text lines
    // together on the left of the ladder without moving the projected disc.
    const auto item = i < l.count ? read(mem, l.list + 4 * i) : 0u;
    const bool ladder = clip == 1280 && height == 720 && item && mem[item + 12] == 7 &&
                        l.count > 1 && y + l.dyIcon < 105 && x >= width + 80;
    if (w <= 0 || (!ladder && x + l.dxIcon + width + 6 <= clip) || clip < 320 || height < 200)
      return;
    Tile t;
    if (!marker(mem, l, i, t) || std::abs(t.x + t.w - x) > 1 || t.x < width + 8 || t.x >= clip)
      return;
    t.x += l.dxIcon;
    t.y += l.dyIcon;
    l.anchor = x;
    l.end = t.x - 5;
    l.left = std::floor(t.x - width);
    l.dy = 0;
    l.flip = true;
    for (uint32_t j = 0; j < l.count; ++j)
    {
      Tile other;
      if (j == i || !marker(mem, l, j, other) || other.x >= t.x ||
          other.x + other.w + width + 12 < l.left || other.y + other.h < t.y || other.y > t.y + t.h)
        continue;
      // A neighbouring objective already occupies the line on the left.
      // Keep both text rows together below this marker (above at the bottom).
      l.left = std::floor(std::min(clip - width - 8, t.x + t.w / 2 - width / 2));
      auto top = t.y + t.h + 2;
      if (top + 64 > height || (top + 64 > 654 && t.y > 544))
        top = t.y - 64;
      l.dy = std::floor(top - y);
      break;
    }
  }
}

extern "C" REX_FUNC(__imp__sub_823B2DE0);
extern "C" REX_FUNC(sub_823B2DE0)
{
  using namespace ao2::gps_labels;
  Labels current;
  struct Restore
  {
    Labels* prior;
    ~Restore() { active = prior; }
  } restore{active};
  active = nullptr;
  if (ctx.lr == 0x823BE26C && ctx.r3.u32 && ctx.r4.u32 && ctx.r5.u32)
  {
    const auto manager = ctx.r3.u32, array = ctx.r4.u32;
    current = {ctx.r5.u32, read(base, array), read(base, array + 4),
             read(base, manager + 60), read(base, manager + 64)};
    if (current.list && current.sizes && current.count && current.count <= 64 && current.types <= 256)
      active = &current;
  }
  __imp__sub_823B2DE0(ctx, base);
}

// A target can still be active while the outer rim of the tile is beyond
// the edge. Restrict its visual rectangle only for the duration of DrawTile.
extern "C" REX_FUNC(__imp__sub_8270C258);
extern "C" REX_FUNC(sub_8270C258)
{
  using namespace ao2::gps_labels;
  const auto canvas = ctx.r3.u32;
  if (ctx.lr == 0x823B2F44 && active && active->canvas == canvas)
  {
    auto& l = *active;
    l.dxIcon = l.dyIcon = 0;
    const auto sx = read(base, canvas + 88), sy = read(base, canvas + 92);
    const float x = std::bit_cast<float>(sx), y = std::bit_cast<float>(sy);
    const float w = float(ctx.f1.f64), h = float(ctx.f2.f64);
    const float cx = number(base, canvas + 80), cy = number(base, canvas + 84);
    if (w > 0 && w <= 256 && h > 0 && h <= 256 && cx >= 320 && cy >= 200 && w + 4 < cx && h + 4 < cy &&
        x > -w && x < cx && y > -h && y < cy)
    {
      float tx = std::clamp(x, 0.0f, cx - w);
      float ty = std::clamp(y, 0.0f, cy - h);
      // Keep GPS actions clear of the campaign objective list and the
      // checkpoint panel. Only offset known action badges, never enemies,
      // aiming marks, NPCs or the actual location of an interaction.
      if (cx == 1280 && cy == 720 && l.index < l.count && w == 64 && h == 64)
      {
        const auto row = read(base, l.list + 4 * l.index);
        const auto kind = row ? base[row + 12] : 255;
        const bool craft = kind == 9, dock = kind == 2;
        if ((kind == 0 || kind == 1 || dock || kind == 4 || kind == 7 || craft) &&
            tx < 848 && ty + h > 168 && ty < 262)
        {
          const float up = 168 - h, down = 262;
          ty = tx >= 328 && ty - up < down - ty ? up : down;
        }
        // While aiming, the boarding prompt and the projected hovercraft
        // can converge near the top edge. Make space for the label and
        // teammate chevrons. Ease out once the disc clears the callout.
        if (craft && ty < 104)
        {
          const float room = 36 * std::clamp((104 - ty) / 30, 0.0f, 1.0f);
          if (tx + room + w + 150 <= cx)
            tx += room;
          else
            ty = 104;
        }
      }
      // In the stock 16:9 command layout, only a mission badge (GPS type
      // 4) can use the nearest free row above or below the command wheel.
      // Firing targets and contextual interaction points stay on the world.
      if (cx == 1280 && cy == 720 && l.index < l.count && w <= 64 && h <= 64 && tx + w + 104 > 1016)
      {
        const auto row = read(base, l.list + 4 * l.index);
        if (row && base[row + 12] == 4)
        {
          if (tx < 1164 && ty < 654 && ty + h > 462)
          {
            const float up = 462 - h, down = 654;
            ty = ty - up < down - ty ? up : down;
          }
          // The disc to our right may be clamped inward at the screen
          // boundary. Leave the distance clear of that disc as well.
          if (tx + w > cx - 168 && tx + w < cx - 64)
          {
            for (uint32_t j = 0; j < l.count; ++j)
            {
              Tile b;
              if (j != l.index && marker(base, l, j, b) && b.x > tx + w && b.x < cx &&
                  b.x + b.w > cx && b.y + b.h > ty && b.y < ty + h)
              {
                tx = std::max(tx - 24, std::min(tx, cx - b.w - w - 104));
                break;
              }
            }
          }
        }
      }
      l.dxIcon = tx - x;
      l.dyIcon = ty - y;
      if (tx != x || ty != y)
      {
        put(base, canvas + 88, std::bit_cast<uint32_t>(tx));
        put(base, canvas + 92, std::bit_cast<uint32_t>(ty));
        __imp__sub_8270C258(ctx, base);
        put(base, canvas + 88, sx);
        put(base, canvas + 92, sy);
        return;
      }
    }
  }
  __imp__sub_8270C258(ctx, base);
}

extern "C" REX_FUNC(__imp__sub_8270C170);
extern "C" REX_FUNC(sub_8270C170)
{
  using namespace ao2::gps_labels;
  const auto canvas = ctx.r3.u32;
  const bool title = ctx.lr == 0x823B2F94;
  if ((title || ctx.lr == 0x823B30CC) && active && active->canvas == canvas)
  {
    auto& l = *active;
    const auto font = read(base, canvas + 60);
    const auto sx = read(base, canvas + 88), sy = read(base, canvas + 92);
    const float x = std::bit_cast<float>(sx), y = std::bit_cast<float>(sy);
    const float w = measure(base, font, ctx.r4.u32);
    if (title)
      place(base, l, x, y, w);
    const bool flip = l.flip && std::abs(x - l.anchor) < 1 && w > 0;
    const bool move = flip || l.dxIcon != 0 || l.dyIcon != 0;
    const float tx = !flip ? x + l.dxIcon :
                     l.dy == 0 ? std::floor(l.end - w) : std::min(l.left, number(base, canvas + 80) - w - 8);
    const float ty = y + (flip && l.dy != 0 ? l.dy : l.dyIcon);
    if (!title)
      l.flip = false;
    if (move && tx >= 0 && ty >= 0 && ty < number(base, canvas + 84))
    {
      put(base, canvas + 88, std::bit_cast<uint32_t>(tx));
      put(base, canvas + 92, std::bit_cast<uint32_t>(ty));
      __imp__sub_8270C170(ctx, base);
      put(base, canvas + 88, sx);
      put(base, canvas + 92, sy);
      return;
    }
  }
  __imp__sub_8270C170(ctx, base);
}
