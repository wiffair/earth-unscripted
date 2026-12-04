# Earth Unscripted Beta 35 — menus and Developer Tools

Download [Beta 35](https://github.com/wiffair/earth-unscripted/releases/tag/v0.24.1-beta.35) for Apple silicon Mac or Windows x64. Both downloads contain Standard and HD.

## What changed

The main menus share Home, Drive, Explore, Garage, Racing, Settings and Help. All controller setup belongs under Settings → Controllers. Button assignments cover the complete action registry, and transmission changes use a controlled physical stop. World/scenery has Reload beside OS Local building data.

Developer Tools is a full-screen menu in the current game. Its enable setting persists until deselected, and exiting circuit/road loans returns to the retained tab/options. All 46 circuit layouts are alphabetic with stable selection. Temporary test cars and run profiles preserve the career and existing cache/storage selection. Fred and local training remain separate user data. Named drivers share the learner, clone knowledge independently, adjust ratings, freeze/thaw learning and exchange expandable `.eudriver` packs. See [Playing](PLAYING.md) and [Packs](PACKS.md).

## Verification

The corrected signed Mac packages passed all eight workflows below with zero captured runtime errors. Counts include repeated per-frame assertions, rather than independent scenarios. Standard ran at 1280×720 and HD at 1920×1080.

| Workflow | Checks |
| --- | --- |
| StandardDeveloper | 40117 |
| HDDeveloper | 37427 |
| RestartEnabled | 290 |
| RestartDisabled | 284 |
| StandardNamedDrivers | 3827 |
| HDFredPersistence | 3739 |
| StandardSelector | 3778 |
| HDSelector | 3779 |

The package inventory and signatures remained unchanged by native tests. Both platforms compiled Standard/HD with identical gameplay assemblies within each platform. Source identity is `f398c6901ad13eb3eda9eb6503158bc9ee719eba98760fe8d0579f0d6bb57865` across 987 runtime C# files. The full production gates ran; the final correction reused only the freshly completed junction numerical subtest with unchanged geometry/verification/fixture inputs and an explicitly qualified nonparticipating menu-layout difference. All other gates reran for Mac and Windows. No new duplicate junction performance result is claimed.

The unchanged portable cache core also retains 22 signed/adversarial directory/ZIP, diagnostics, memo and cancellation checks. Signed EWC surfaces remain a numerical preview, without physical driving admission.

The Windows archive is cross-built and byte-verified. Its native packaged headless smoke result is recorded in the release's final VERIFICATION asset and [Windows packaged workflow](https://github.com/wiffair/earth-unscripted/actions/workflows/windows-release.yml). Website/update-feed promotion waits for that workflow to pass. Headless startup does not qualify rendered Windows driving or physical controller/wheel hardware.

An earlier Source06 package completed its scenario but captured a first-open GUILayout error; it was rejected and never installed/published. The corrected menu waits for a valid Layout before drawing its body.

## Remaining incidents

[#112](https://github.com/wiffair/earth-unscripted/issues/112) remains open for general intermittent HDRP startup presentation timing, although the normal developer menu no longer launches a child. The render-readiness guard remains intact. Existing worldwide loading/closures[#98](https://github.com/wiffair/earth-unscripted/issues/98), saved-position branch[#99](https://github.com/wiffair/earth-unscripted/issues/99), Fred road stopping[#100](https://github.com/wiffair/earth-unscripted/issues/100), tunnel/daylight bloom[#101](https://github.com/wiffair/earth-unscripted/issues/101) and stationary traffic[#58](https://github.com/wiffair/earth-unscripted/issues/58) are not resolved by this menu update. Experimental circuit presence does not certify every layout. The Mac beta is ad-hoc signed, not notarized; Windows has no publisher signing certificate.

[Beta 34's worldwide-loading evidence](BETA34_VERIFICATION.md) is retained separately.
