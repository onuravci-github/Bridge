#!/bin/bash
# Builds Bridge.app for Apple Silicon and Intel and packs it (run on a Mac):  Mac/package.sh [output folder]
# Result: Bridge-<version>-Mac-<arm64|x64>.dmg (for people) and .zip + .sha256 (for the in-app update).
#
# SIGN_ID         name of a code-signing certificate. Without one the app is signed "ad hoc": every version is then a new app to macOS,
#                 which may ask again about the local network and the keychain after each update. Always use the same certificate.
# NOTARY_PROFILE  with an Apple "Developer ID Application" certificate: the name saved by "xcrun notarytool store-credentials".
#                 Turns on what Apple asks for and has the app checked by Apple, so it opens without a warning.
#
# Nothing else goes in: Moonlight and Tailscale are the user's own downloads from their official pages.
set -euo pipefail
cd "$(dirname "$0")"
out="${1:-../Dist/Mac}"; mkdir -p "$out"; out="$(cd "$out" && pwd)"
version=$(sed -n 's/.*AssemblyInformationalVersion("\([^"]*\)").*/\1/p' ../src/AssemblyInfo.cs | head -1)
[ -n "$version" ] || { echo "No version found in src/AssemblyInfo.cs"; exit 1; }
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT

# icon in all sizes from the 512 px picture
icon=../docs/icon-512.png
mkdir "$work/Bridge.iconset"
for s in 16 32 128 256; do
  sips -z $s $s "$icon" --out "$work/Bridge.iconset/icon_${s}x${s}.png" >/dev/null
  sips -z $((s*2)) $((s*2)) "$icon" --out "$work/Bridge.iconset/icon_${s}x${s}@2x.png" >/dev/null
done
cp "$icon" "$work/Bridge.iconset/icon_512x512.png"
iconutil -c icns "$work/Bridge.iconset" -o "$work/Bridge.icns"

# only for notarization: Apple's hardened runtime, and what .NET (compiling while running) needs under it
cat > "$work/entitlements.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>com.apple.security.cs.allow-jit</key><true/>
</dict></plist>
PLIST

if [ -n "${NOTARY_PROFILE:-}" ] && [ -z "${SIGN_ID:-}" ]; then echo "NOTARY_PROFILE needs SIGN_ID" >&2; exit 1; fi
sign() {  # sign <file or app> [more options, used for notarization only]
  local what="$1"; shift
  if [ -n "${NOTARY_PROFILE:-}" ]; then codesign --force --options runtime --timestamp -s "$SIGN_ID" "$@" "$what"
  else codesign --force -s "${SIGN_ID:--}" "$what"; fi
}

for arch in arm64 x64; do
  dotnet publish Bridge.Mac.csproj -c Release -r osx-$arch --self-contained true -p:PublishSingleFile=true -p:DebugType=none -o "$work/$arch" -nologo -v quiet
  app="$work/pack-$arch/Bridge.app"; res="$app/Contents/Resources"; mkdir -p "$app/Contents/MacOS" "$res/en.lproj" "$res/tr.lproj"
  cp -R "$work/$arch/" "$app/Contents/MacOS/"
  cp "$work/Bridge.icns" "$res/"; cp ../LICENSE "$res/LICENSE.txt"; cp Inter-OFL.txt THIRD-PARTY.txt "$res/"; sed "s/@VERSION@/$version/g" Info.plist > "$app/Contents/Info.plist"
  echo '"NSLocalNetworkUsageDescription" = "Bridge finds your other computers on your home network and connects to them.";' > "$res/en.lproj/InfoPlist.strings"
  echo '"NSLocalNetworkUsageDescription" = "Bridge, ev ağındaki diğer bilgisayarlarını bulur ve onlara bağlanır.";' > "$res/tr.lproj/InfoPlist.strings"
  plutil -lint "$app/Contents/Info.plist" "$res"/*.lproj/InfoPlist.strings >/dev/null
  chmod +x "$app/Contents/MacOS/Bridge"
  # libraries first, then the app around them (Apple Silicon needs at least an ad-hoc signature)
  find "$app/Contents/MacOS" -name '*.dylib' -print0 | while IFS= read -r -d '' lib; do sign "$lib"; done
  sign "$app" --entitlements "$work/entitlements.plist"
  codesign --verify --strict "$app"
  if [ -n "${NOTARY_PROFILE:-}" ]; then
    ditto -c -k --keepParent "$app" "$work/notary-$arch.zip"
    xcrun notarytool submit "$work/notary-$arch.zip" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$app"   # fails if Apple refused the app, and with it this script
  fi
  name="Bridge-$version-Mac-$arch"
  ditto -c -k --keepParent "$app" "$out/$name.zip"
  (cd "$out" && shasum -a 256 "$name.zip" > "$name.zip.sha256")
  ln -s /Applications "$work/pack-$arch/Applications"
  # hdiutil sometimes answers "Resource busy" on build machines: try again (-ov replaces a half-made one)
  for try in 1 2 3 4 5 6 7 8; do
    if hdiutil create -ov -volname "Bridge $version" -size "$(( $(du -sm "$work/pack-$arch" | cut -f1) * 5 / 4 + 60 ))m" -srcfolder "$work/pack-$arch" -format UDZO "$out/$name.dmg"; then break; fi
    if [ "$try" = 8 ]; then echo "The disk image could not be made" >&2; exit 1; fi
    sleep $((try * 3))
  done
done
ls -lh "$out"
