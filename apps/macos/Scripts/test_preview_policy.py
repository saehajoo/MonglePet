"""Run with python3 apps/macos/Scripts/test_preview_policy.py."""
import unittest
import xml.etree.ElementTree as ET

from preview_policy import NAMESPACE, SPARKLE, previous_threshold, set_priority, validate_priority


def release(build, previous=0, required=False):
    item = ET.Element("item")
    ET.SubElement(item, SPARKLE + "version").text = str(build)
    set_priority(item, previous, required)
    return item


class PriorityTests(unittest.TestCase):
    def test_required_floor_survives_later_recommendations(self):
        ET.register_namespace("sparkle", NAMESPACE)
        floor = previous_threshold([])
        for build, required, expected in [(23, False, 0), (24, True, 24), (25, False, 24),
                                          (26, False, 24), (27, True, 27)]:
            item = release(build, floor, required)
            encoded = ET.tostring(item, encoding="unicode")
            if expected:
                self.assertIn(f'<sparkle:criticalUpdate sparkle:version="{expected}"', encoded)
            else:
                self.assertNotIn("criticalUpdate", encoded)
            floor = previous_threshold([ET.fromstring(encoded)])
            self.assertEqual(floor, expected)

    def test_reject_dropped_lower_future_or_arbitrary_threshold(self):
        for threshold in [0, 23, 25, 27]:
            with self.subTest(threshold=threshold), self.assertRaises(SystemExit):
                validate_priority(release(26, threshold), 24)

    def test_reject_ambiguous_and_malformed_thresholds(self):
        for value in [None, "", "0", "-1", "024", "1.11.0"]:
            item = release(25)
            node = ET.SubElement(item, SPARKLE + "criticalUpdate")
            if value is not None:
                node.set(SPARKLE + "version", value)
            with self.subTest(value=value), self.assertRaises(SystemExit):
                previous_threshold([item])
        item = release(25, 24)
        ET.SubElement(item, SPARKLE + "criticalUpdate")
        with self.assertRaises(SystemExit):
            previous_threshold([item])


if __name__ == "__main__":
    unittest.main()
