"""Create the signed appcast asset locally, before publishing a macOS Preview."""
import argparse
from pathlib import Path
import plistlib
import re
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

from preview_policy import SPARKLE, previous_threshold, require, NAMESPACE, set_priority

ROOT = Path(__file__).resolve().parents[3]
ACCOUNT = "kr.mapleroom.MonglePet.preview"
ET.register_namespace("sparkle", NAMESPACE)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("zip", type=Path)
    parser.add_argument("tag")
    parser.add_argument("notes", type=Path, help="Plain text UTF-8 release summary")
    parser.add_argument("--bin", type=Path, required=True, help="Sparkle bin directory")
    parser.add_argument("--required", action="store_true",
                        help="Make this build required for all earlier builds. Otherwise inherit the prior threshold.")
    args = parser.parse_args()
    target = args.zip.with_suffix(".appcast.xml")
    require(not target.exists(), f"Refusing to overwrite {target}")
    match = re.fullmatch(r"macos-v((?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2})-preview\.[1-9][0-9]*", args.tag)
    require(match, "Invalid macOS Preview tag")
    version = match[1]
    with zipfile.ZipFile(args.zip) as archive:
        info = plistlib.loads(archive.read("MonglePet.app/Contents/Info.plist"))
        require(archive.testzip() is None, "Damaged archive")
    build = info["CFBundleVersion"]
    require(re.fullmatch(r"[1-9][0-9]*", build), "Invalid build number")
    require(info["CFBundleShortVersionString"] == version, "Tag does not match bundle")
    require(info["CFBundleIdentifier"] == "kr.mapleroom.MonglePet", "Wrong app")
    require(args.zip.name == f"MonglePet-{version}-build.{build}-preview.zip", "Wrong ZIP name")
    source = plistlib.loads((ROOT / "apps/macos/MonglePet-Info.plist").read_bytes())
    for field in ("SUFeedURL", "SUPublicEDKey", "SURequireSignedFeed", "SUVerifyUpdateBeforeExtraction"):
        require(info.get(field) == source[field], f"Unexpected {field}")
    public = subprocess.check_output([args.bin / "generate_keys", "--account", ACCOUNT, "-p"], text=True)
    require(public.strip() == info["SUPublicEDKey"], "Wrong Keychain account")
    signer = [args.bin / "sign_update", "--account", ACCOUNT]
    previous = ROOT / "updates/macos/appcast.xml"
    subprocess.run([*signer, "--verify", previous], check=True)
    items = ET.parse(previous).findall("./channel/item")
    threshold = previous_threshold(items)
    for item in items:
        require(int(build) > int(item.findtext(SPARKLE + "version")), "Build must increase")
        old = item.findtext(SPARKLE + "shortVersionString")
        require(tuple(map(int, version.split("."))) >= tuple(map(int, old.split("."))), "Downgrade")
    signature = subprocess.check_output([*signer, "-p", args.zip], text=True).strip()
    subprocess.run([*signer, "--verify", args.zip, signature], check=True)
    rss = ET.Element("rss", version="2.0")
    channel = ET.SubElement(rss, "channel")
    ET.SubElement(channel, "title").text = "MonglePet macOS Preview"
    item = ET.SubElement(channel, "item")
    ET.SubElement(item, "title").text = f"MonglePet {version} ({build})"
    ET.SubElement(item, SPARKLE + "version").text = build
    set_priority(item, threshold, args.required)
    ET.SubElement(item, SPARKLE + "shortVersionString").text = version
    ET.SubElement(item, SPARKLE + "minimumSystemVersion").text = info["LSMinimumSystemVersion"]
    ET.SubElement(item, "description", {SPARKLE + "format": "plain-text"}).text = args.notes.read_text(encoding="utf-8")
    ET.SubElement(item, "enclosure", {
        "url": f"https://github.com/saehajoo/MonglePet/releases/download/{args.tag}/{args.zip.name}",
        "type": "application/zip", "length": str(args.zip.stat().st_size),
        SPARKLE + "edSignature": signature,
    })
    with tempfile.TemporaryDirectory(dir=target.parent) as working:
        candidate = Path(working) / "appcast.xml"
        ET.ElementTree(rss).write(candidate, encoding="utf-8", xml_declaration=True)
        subprocess.run([*signer, candidate], check=True)
        subprocess.run([*signer, "--verify", candidate], check=True)
        with target.open("xb") as output:
            output.write(candidate.read_bytes())
    print(target)


if __name__ == "__main__":
    main()
