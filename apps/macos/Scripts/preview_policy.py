"""Shared validation for the signing Mac and the GitHub release workflow."""
import re
import xml.etree.ElementTree as ET

NAMESPACE = "http://www.andymatuschak.org/xml-namespaces/sparkle"
SPARKLE = "{" + NAMESPACE + "}"


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def required_build(item):
    """Return zero before the first required Preview. Sparkle compares build numbers."""
    elements = item.findall(SPARKLE + "criticalUpdate")
    require(len(elements) <= 1 and len(elements) == len(list(item.iter(SPARKLE + "criticalUpdate"))),
            "Expected at most one top-level criticalUpdate")
    if not elements:
        return 0
    value = elements[0].get(SPARKLE + "version", "")
    require(re.fullmatch(r"[1-9][0-9]*", value) and int(value) <= int(item.findtext(SPARKLE + "version")),
            "Invalid required build")
    return int(value)


def previous_threshold(items):
    require(len(items) <= 1, "Expected one current Preview or the initial empty feed")
    return required_build(items[0]) if items else 0


def set_priority(item, previous, required):
    threshold = int(item.findtext(SPARKLE + "version")) if required else previous
    if threshold:
        ET.SubElement(item, SPARKLE + "criticalUpdate", {SPARKLE + "version": str(threshold)})
    validate_priority(item, previous)


def validate_priority(item, previous):
    build = int(item.findtext(SPARKLE + "version"))
    require(required_build(item) in (previous, build), "Required build must carry forward or match this release")
