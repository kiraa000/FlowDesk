# Offline Unicode / CLDR name table

`emoji.tsv` is the bundled, compact table behind `FlowDesk.Core.Palette.EmojiCatalog`. It is loaded lazily from
the assembly's embedded resources; nothing is fetched at run time.

## Source data

| File | Version / date | SHA-256 of the fetched source |
|---|---|---|
| `emoji-test.txt`, <https://unicode.org/Public/emoji/latest/emoji-test.txt> | Emoji 18.0, 2026-04-30 | `8F3735CDA1F92A779D78AF67CF86066BB1F07143DC22F2AC29394D9BC57AB21A` |
| CLDR `common/annotations/en.xml`, <https://raw.githubusercontent.com/unicode-org/cldr/main/common/annotations/en.xml> | CLDR main, fetched 2026-11-23 | `14D0E9BB5003C085250DF4AC7BD7BA1E26D92E74174D7A3A2F42DC16E07FB155` |
| CLDR `common/annotationsDerived/en.xml`, <https://raw.githubusercontent.com/unicode-org/cldr/main/common/annotationsDerived/en.xml> | CLDR main, fetched 2026-11-23 | `A4A6C1A4C341D94179CB116623C5F44C47400A5BC55DA483423EF7430ECF622E` |

CLDR files carry `SPDX-License-Identifier: Unicode-3.0` and are Copyright © 1991-2026 Unicode, Inc. The
Unicode License V3 text is in [LICENSE.txt](LICENSE.txt); it applies to this derived table.

## Table format

UTF-8, one entry per line, tab separated:

```
symbol <TAB> English short name <TAB> keywords separated by semicolons
```

The symbol is the fully-qualified emoji sequence or the annotated character. Names and keywords come from the
CLDR English `tts` annotations and category keywords; emoji-test supplies the Emoji 18.0 order, group names,
subgroup names and every fully-qualified sequence. U+FE0F is ignored when matching a table row to a CLDR entry.
The table contains emoji sequences and text symbols (arrows, maths, currency, shapes, punctuation) that CLDR
annotates.

`emoji.tsv` was generated from the three source files above with a one-off script; the script is not shipped.
Regenerate it only from the same upstream files and update this file and the hashes when the sources change.
