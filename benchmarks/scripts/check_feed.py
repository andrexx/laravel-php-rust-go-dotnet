"""Verify the benchmark fixture in the same full HTML page oha will request."""

import json
import sys
from html.parser import HTMLParser


class InertiaPage(HTMLParser):
    def __init__(self):
        super().__init__()
        self.reading_page = False
        self.page = ""

    def handle_starttag(self, tag, attrs):
        attributes = dict(attrs)
        if tag == "script" and attributes.get("data-page") == "app":
            self.reading_page = True
        elif tag == "div" and attributes.get("id") == "app" and "data-page" in attributes:
            self.page = attributes["data-page"]

    def handle_data(self, text):
        if self.reading_page:
            self.page += text

    def handle_endtag(self, tag):
        if tag == "script":
            self.reading_page = False


html = InertiaPage()
html.feed(sys.stdin.read())
if not html.page:
    sys.exit("Expected a full Inertia HTML page for the seeded feed.")
page = json.loads(html.page)
chirps = page.get("props", {}).get("chirps", [])
if page.get("component") != "Chirps/Index" or len(chirps) != 50:
    sys.exit(f"Expected 50 seeded chirps on Chirps/Index, got {len(chirps)} on {page.get('component')}.")
print(len(chirps))
