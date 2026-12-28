// ui_theme.h - The port's own screens in the launcher's look (see ui_theme.cpp):
// Pixel corners, a rose accent and warm type over the same ink as WitchWare.
#pragma once

#include <imgui.h>

#include <initializer_list>
#include <string>
#include <vector>

namespace ao2::ui
{
  enum class FontKind
  {
    kTitle,   // Segoe UI Semibold: screen titles
    kHeading, // Segoe UI Semibold: names, card titles
    kBody,    // Segoe UI: text, buttons
    kSmall,   // Segoe UI: labels, hints
    kLabel,   // Segoe UI Semibold: captions in letter-spaced capitals (buttons, sections)
  };

  // The font files to try for a screen, the best first: those of `system_paths` that exist, then the package's Tektur,
  // for a system without them (Wine, Proton). Each has Latin-1 and Cyrillic.
  std::vector<std::string> FontFiles(std::initializer_list<const char *> system_paths);

  // ImGui font setup of a drawer (inside its ConfigureFonts, its context
  // current): adds the theme's fonts to `atlas`. Leaves FontDefault alone.
  void AddFonts(ImFontAtlas *atlas);

  // Inside an ImGui frame: the font of the current context (its default font
  // when the theme's could not be loaded) and its size on this screen.
  ImFont *Font(FontKind kind);
  float FontSize(FontKind kind);
  // The screen's scale against 1080 lines, and the zoom of what is being drawn.
  float Scale();
  // While alive, Scale() and the fonts are `zoom` times bigger (1..): a screen that wants to be larger
  // than the others (its text stays sharp up to kBakedZoom).
  constexpr float kBakedZoom = 1.6f;
  struct ZoomScope
  {
    explicit ZoomScope(float zoom);
    ~ZoomScope();
    ZoomScope(const ZoomScope &) = delete;
    ZoomScope &operator=(const ZoomScope &) = delete;

  private:
    float previous_;
  };

  // WitchWare / HexTheme.cs. sRGB values shared by the launcher and the game.
  constexpr ImU32 kAccent = IM_COL32(255, 96, 158, 255);
  constexpr ImU32 kAccentLight = IM_COL32(255, 243, 229, 255);
  constexpr ImU32 kInk = IM_COL32(21, 17, 36, 255);
  constexpr ImU32 kPanel = kInk;
  constexpr ImU32 kText = kAccentLight;
  constexpr ImU32 kMuted = IM_COL32(188, 178, 206, 255);
  constexpr ImU32 kPlum = IM_COL32(42, 35, 62, 255);
  constexpr ImU32 kEdge = IM_COL32(73, 57, 87, 255);
  constexpr ImU32 kLilac = IM_COL32(200, 173, 255, 255);
  constexpr ImU32 kBlush = IM_COL32(255, 152, 194, 255);
  constexpr ImU32 kFooter = IM_COL32(30, 24, 47, 255);
  constexpr ImU32 kGold = IM_COL32(255, 220, 148, 255);
  constexpr ImU32 kGreen = IM_COL32(140, 236, 177, 255);
  constexpr ImU32 kRed = IM_COL32(255, 136, 121, 255);
  constexpr ImU32 kWhite = IM_COL32(255, 255, 255, 255);

  void Tile(ImDrawList *dl, ImVec2 min, ImVec2 max, ImU32 fill);
  void Box(ImDrawList *dl, ImVec2 min, ImVec2 max, ImU32 fill, ImU32 edge);
  void Spark(ImDrawList *dl, ImVec2 center, float step, ImU32 col);
  void FitText(ImDrawList *dl, FontKind kind, ImVec2 min, ImVec2 max, ImU32 col, const char *text, float align = 0.0f);

  // A corner radius for `px` (at 1080 lines): the boxes' slight rounding.
  float Round(float px);
  // A row's or box's back (`fill`, with a soft shadow), its frame, and the
  // state mark inside its left edge.
  void Card(ImDrawList *dl, ImVec2 min, ImVec2 max, ImU32 fill);
  void Frame(ImDrawList *dl, ImVec2 min, ImVec2 max, ImU32 col, float thickness);
  void Bar(ImDrawList *dl, ImVec2 min, ImVec2 max, ImU32 col);

  // `col` with its alpha multiplied by `alpha` (0..1).
  ImU32 Fade(ImU32 col, float alpha);
  ImU32 Mix(ImU32 a, ImU32 b, float t);

  float Clamp01(float t);
  float EaseOutCubic(float t);
  float EaseOutBack(float t);
  // Moves `current` toward `target` at `speed` (1/s), frame rate independent.
  float Approach(float current, float target, float speed);

  ImVec2 TextSize(FontKind kind, const char *text);
  void Text(ImDrawList *dl, FontKind kind, ImVec2 pos, ImU32 col, const char *text);
  // Titles, labels, buttons: text keyed in capitals is drawn in sentence case
  // (abbreviations and words with digits stay), like the launcher's captions.
  ImVec2 CapsSize(FontKind kind, const char *text);
  void Caps(ImDrawList *dl, FontKind kind, ImVec2 pos, ImU32 col, const char *text);
  // Diagonal hazard stripes filling a rectangle, scrolled by `offset` px.
  void Stripes(ImDrawList *dl, ImVec2 min, ImVec2 max, float width, float offset, ImU32 col);
  // A spinning arc (busy).
  void Spinner(ImDrawList *dl, ImVec2 center, float radius, float thickness, ImU32 col);
  void Check(ImDrawList *dl, ImVec2 center, float size, float thickness, ImU32 col);
  void Cross(ImDrawList *dl, ImVec2 center, float size, float thickness, ImU32 col);
  // A key cap ("F6") at `pos` (top left), `height` tall; returns its width.
  float KeyCap(ImDrawList *dl, ImVec2 pos, float height, const char *key, float alpha,
               FontKind kind = FontKind::kLabel);

  enum class ButtonStyle
  {
    kPrimary, // paper, filled
    kOutline, // hairline frame
    kDanger,  // red outline
  };
  // A button at `pos` (screen) of `size`, in the current window; true when
  // clicked. Disabled: greyed, never clicked.
  bool Button(const char *id, ImVec2 pos, ImVec2 size, const char *label, ButtonStyle style, bool enabled,
              float alpha);
} // namespace ao2::ui
