# Documentation pages

Pages for the BitMagic documentation site (`BitMagic/BitMagic.Documentation`), written to its `STYLE.md`. They live here until they're added there:

- copy `Oscar64/` to `BitMagic.Documentation/Oscar64/`;
- copy `../icon.png` to `BitMagic.Documentation/Images/Oscar64Icon.png` (the landing page's `image`);
- add the section to `BitMagic.Documentation/_data/nav.yml`, after BASIC:

```yaml
- title: C with Oscar64
  url: /oscar64/
  children:
    - title: Debugging
      url: /oscar64/debugging
    - title: Settings
      url: /oscar64/settings
```

The extension's own README (`vscode/README.md`) is what the Marketplace shows.
