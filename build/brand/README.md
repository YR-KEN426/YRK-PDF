# YRK LAB logo

The flask, its colours and the "YRK LAB" letters are the same in every version; only what is shown changes.

| File | Shows | Use it for |
|---|---|---|
| `yrk-lab-mark.png` | the flask with the Y | program and browser-tab icons of YRK LAB itself |
| `yrk-lab.png` | flask + YRK LAB | website header or footer, menus, profile pictures |
| `yrk-lab-slogan.png` | flask + YRK LAB + "Your Reliable Kit" | the About window and start pages when there is room; covers, posters, introducing the company |

The rule: to be remembered, no slogan; to introduce who we are, with the slogan. At small sizes, where the slogan
cannot be read, use `yrk-lab.png`.

These are the full-size masters (transparent PNG). The program and the website use copies made from them:
`src/Yrk.PdfStudio.App/Assets/yrk-lab-slogan.png` (About) and `docs/release-repo/site-src/img/yrk-lab.png` (website footer).

## YRK PDF icons

Run `powershell -NoProfile -ExecutionPolicy Bypass -File build\make-icon.ps1` from the repo root to regenerate
the icons from YRK's original artwork in `build/icon-source.png`. The program and 128 px website icon use a
white Y on a red tile. Explorer uses the paper icons with navy bands for PDF and AI, and teal bands for DWG
and DXF. File icons below 32 px use plain bands. Pass `-PreviewDir` to export PNG previews at 256, 48, 32,
24 and 16 px.
