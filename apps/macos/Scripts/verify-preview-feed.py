"""Verify both published assets with the app's public key. Requires OpenSSL 3."""
import argparse
from base64 import b64decode
from pathlib import Path
import plistlib
import re
import subprocess
import tempfile
import xml.etree.ElementTree as ET

from preview_policy import SPARKLE, previous_threshold, require, validate_priority

ROOT = Path(__file__).resolve().parents[3]


def verify(data, signature, public):
    with tempfile.TemporaryDirectory() as directory:
        path = Path(directory)
        # RFC 8410 SubjectPublicKeyInfo prefix for an Ed25519 raw public key.
        (path / "public.der").write_bytes(bytes.fromhex("302a300506032b6570032100") + public)
        (path / "file").write_bytes(data)
        (path / "sig").write_bytes(b64decode(signature, validate=True))
        subprocess.run([
            "openssl", "pkeyutl", "-verify", "-rawin", "-pubin", "-keyform", "DER",
            "-inkey", "public.der", "-in", "file", "-sigfile", "sig"
        ], cwd=path, check=True)


def verify_feed(data, public):
    content, sep, trailer = data.rpartition(b"<!-- sparkle-signatures:\n")
    match = re.fullmatch(rb"edSignature: (\S+)\nlength: (\d+)\n-->\s*", trailer)
    require(sep and match and int(match[2]) == len(content), "Missing or invalid feed signature")
    verify(content, match[1], public)
    return ET.fromstring(content).findall("./channel/item")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag")
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    key = plistlib.loads((ROOT / "apps/macos/MonglePet-Info.plist").read_bytes())["SUPublicEDKey"]
    public = b64decode(key, validate=True)
    feed, = args.directory.glob("*.appcast.xml")
    archive, = args.directory.glob("*-preview.zip")
    item, = verify_feed(feed.read_bytes(), public)
    build = item.findtext(SPARKLE + "version")
    version = item.findtext(SPARKLE + "shortVersionString")
    require(re.fullmatch(r"[1-9][0-9]*", build), "Invalid build")
    require(re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", version), "Invalid version")
    require(re.fullmatch(r"macos-v" + re.escape(version) + r"-preview\.[1-9][0-9]*", args.tag), "Unexpected tag")
    require(archive.name == f"MonglePet-{version}-build.{build}-preview.zip", "Unexpected archive")
    enclosure, = item.findall("enclosure")
    expected = f"https://github.com/saehajoo/MonglePet/releases/download/{args.tag}/{archive.name}"
    require(enclosure.get("url") == expected, "Wrong download URL")
    require(enclosure.get("length") == str(archive.stat().st_size), "Incorrect file size")
    verify(archive.read_bytes(), enclosure.get(SPARKLE + "edSignature"), public)
    previous = (ROOT / "updates/macos/appcast.xml").read_bytes()
    items = verify_feed(previous, public)
    validate_priority(item, previous_threshold(items))
    if previous != feed.read_bytes():
        for old in items:
            require(int(build) > int(old.findtext(SPARKLE + "version")), "Stale build")
            prior = old.findtext(SPARKLE + "shortVersionString")
            require(tuple(map(int, version.split("."))) >= tuple(map(int, prior.split("."))), "Downgrade")


if __name__ == "__main__":
    main()
