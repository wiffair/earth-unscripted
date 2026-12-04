# Earth Unscripted Beta 34 — worldwide loading

Version **0.24.1-beta.34**, published candidate derived from worldwide-loading candidate 57. Both Standard (SD) and HD are included in each Mac and Windows download.

## Global repairs

- Terrain acquisition encloses downstream road widths, interpolation, tunnel probes and transformed sample bounds. Missing coverage still fails validation.
- Structural contact ownership, walking lifts, optional parking, ambiguous topology and road/tunnel preparation have focused regressions. An unavailable lift or optional parking section does not abort the surrounding map.
- Bounded, reported road closures allow the remaining certified geometry to load. A short, source-connected service connector is tried before closing the whole conflict witness; all remaining roads are regenerated and refitted. No location ID exception, flat-terrain substitute or silent validation bypass.
- Empty road coverage can start on valid terrain. Coarse desert/snow materials and terrain navigation support off-road exploration; these are approximations, not surveyed surface classifications or physical sand simulation.
- Provider provenance, quality, coordinate systems, nodata and source identities remain explicit. NSW stereo terrain is photogrammetric, not LiDAR or measured road decks. Player and worker provider catalogues now match.

## Monaco evidence and remaining incidents

Two full production areas now close the 6.799 m service connector instead of the connected descent. Other independent conflicts still close additional roads: this is not a claim that Monaco has only one closure. The main ring/join/descent roads remain.

Candidate 57 passed fresh startup (293.655 s) and cached startup (42.008/42.898 s), using the normal profile, Fred selected, top-spec Brook and traffic off. Manual driving crossed the approach, underground ring and mapped ramp join and covered almost all of the 152.181 m descent. The final 4.2 m exit was not verified continuously. The final rolling buffer contained 96.025 m of motion; 97 moving samples had four contacts, 53 on asphalt at all four wheels. Other samples included wall/shoulder/terrain contacts.

- [Worldwide loading and reported closures #98](https://github.com/wiffair/earth-unscripted/issues/98).
- [Saved position changes branch #99](https://github.com/wiffair/earth-unscripted/issues/99).
- [Fred auto-drive stops early #100](https://github.com/wiffair/earth-unscripted/issues/100).
- [Tunnel/terrain distortion and daylight bloom #101](https://github.com/wiffair/earth-unscripted/issues/101).
- Original New York tunnel-fit [#57](https://github.com/wiffair/earth-unscripted/issues/57) and Brooklyn–Battery coverage [#55](https://github.com/wiffair/earth-unscripted/issues/55) remain open. Monaco results do not resolve these other locations.

Background acquisition of unvisited surrounds still encountered provider outages/bounded query limits. No unrestricted worldwide streaming, full city fidelity or automatic Monaco through-route pass is claimed.

## Verification and packaging

Candidate logic: 68 focused Python regressions; Unity 883 physical-support, 296 pedal and six tunnel-wall checks. Two production Monaco tiles passed (218.929 s/3653 features and 322.777 s/3828 features). The [location matrix](WORLDWIDE_LOADING_MATRIX.md) records earlier native checks separately from this publication build.

Release versioning and public metadata paths differ from the private candidate. Metadata-only path redaction rebinds exact fixture hashes; source geometry and raster hashes are unchanged. Original private evidence is retained. Runtime source identity: `d284ee5b43589ad04dbd443daea12b4bfe81be0a74b908d615118fa015ecf11a`. Worker identity: `b77656c796aabbbede41cf685c17342bd985933d50335860b1ef45e5575e7f0a`. Packaged platform checks are recorded in the release verification asset. Rendered Windows driving requires Windows hardware.

## Reporting

[Report a map issue](https://earthunscripted.com/report-map) accepts a locally exported report. It shows the bounded road/lift/parking details for review, then opens a prefilled GitHub issue. The user submits it. The reporting worker does not receive the local JSON or automatically file an incident.

Final packaged checks: Mac Standard and HD cached Monaco startup and bounded manual motion passed with established Fred/Brook profile and traffic off (1.651 m and 45.441 m recent buffers, four contacts). Both packaged Windows headless players/workers/GIS/launcher/updater passed in [read-only CI](https://github.com/wiffair/earth-unscripted/actions/runs/46546401196). These are package smoke checks; rendered Windows driving and full Monaco exit remain unverified. The actual Beta34 native 67-record export also passed the deployed reporting client’s local preview.
