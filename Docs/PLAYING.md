# Getting started

Download [Beta 35](https://github.com/wiffair/earth-unscripted/releases/tag/v0.24.1-beta.35)
for your computer, extract the ZIP and open Earth Unscripted.

## Mac

Choose the **macOS-arm64 ZIP** for an Apple silicon Mac
(M1 or newer) running **macOS 15 or newer**. Open **Earth Unscripted Beta.app**, or
drag the app into Applications first.

macOS may ask you to approve the beta in **System Settings → Privacy & Security**.
Check that your download came from this project's release before approving it.

## Windows

Choose the **Windows-x64 ZIP** for 64-bit Windows 10 or 11.
Use **Extract All**, then open **Earth Unscripted.exe** in the extracted folder.
Keep the launcher and its `Players` folders together.

Windows may show a reputation warning because the beta has no publisher signing
certificate.

## Standard or HD?

| Choice | Best for |
| --- | --- |
| **Standard** | Better performance and lighter graphics workloads |
| **HD** | Richer lighting and reflections on more capable hardware |

Both choices share your progress. Start with Standard if you are unsure.
Save and close the current drive before switching versions.

## Your first drive

Choose a location, prepare the area, then select a road to start driving. New
areas need internet access and may take longer to prepare on the first visit.
The game keeps visited areas in its adjustable caches.

Click the small map to pause, browse the larger map and choose a destination.
Follow the route on the driving map, or save a location to return to later.
The game also remembers where you finished your last drive.

Settings include controller feedback, audio, graphics and cache sizes. Beta
progress is saved separately from the original live game.

## Finding things in Beta 35

Pause with **Esc** or your controller's Pause button. Home has six categories;
the same categories remain available across the top of the other menu screens.
The path beneath them shows where you are. **Back** returns one level; close or
cancel a picker or confirmation before leaving its owning screen. Choosing a
category keeps the game paused. Use **Resume drive** when you want to continue.

| Menu | What you will find |
| --- | --- |
| **Drive** | Resume, car lights and parking controls, career snapshots, cockpit setup, repair, recovery and towing |
| **Explore** | Place search, map and route planning, saved locations, weather/time, bundled locations and map/scenery packs |
| **Garage** | Owned cars, upgrades, built-in car purchases, car packs and paint |
| **Racing** | Circuit sessions, race setup and circuit car hire |
| **Settings** | Display, Audio, Controllers, Driving assists, World/scenery, Interface, Cache/storage, Updates and Developer tools |
| **Help** | Controls guide, diagnostics, benchmark drives, beta information, credits and licences |

Use the mouse, arrow keys or controller to navigate. **Enter / Button South**
selects; **Backspace / Button East** goes back. The right stick scrolls lists.
The footer shows your current controller bindings. The keyboard remains usable
while controller settings are being changed.

### Controllers and transmission

All setup is under **Settings → Controllers**: **Button assignments**,
**Wheel & pedals**, **Transmission & shifter**, and **Vibration & force feedback**.
Button assignments groups driving, camera, menu and other actions. Select an
action, supply a button or axis, then review and apply the choice. Cancel keeps
the previous binding; conflicts and defaults have explicit confirmation.
Pause is available across driving and menus, so sharing its button requires
replacing that assignment. Driving-only engineer actions may share menu buttons;
menu selections keep control while a menu is open.

Select Automatic, Semi-auto or Manual in Transmission & shifter. If the car is
moving, the game brakes to a stop before applying the new mode. You can cancel
while it is pending. The car stays paused afterward until you resume driving.

### World data and developer tools

**Settings → World & scenery** contains the OS Local building-data option and
its adjacent **Reload world** action. Reload applies the preference at your
current location while preserving the career and owned car. Preparation can be
cancelled; follow the recovery choices if loading fails.

Enable the developer menu under **Settings → Developer tools**. The visible
entry and **F10** open a full-screen menu in the current game. The setting remains
enabled after restarting until you deselect it. The tabs contain **Circuits**,
**Road drives**, **Generation**, **33b cache** and **Drivers**. Test runs use
temporary cars and separate run profiles; exiting a run returns to Developer
Tools with its tab and choices retained. Close the tools to return to your career.

The Drivers tab keeps Fred and his existing training. Create named drivers using
the same learner, optionally clone another driver’s knowledge, and adjust skill
and natural ability. **Freeze learning** keeps existing knowledge usable without
saving further learning; thaw it to resume. Export/import `.eudriver` ZIP packs
to exchange a driver’s profile and knowledge. Imports create a separate identity
and refuse name collisions. The versioned format preserves optional passive
extensions for future appearance and race-suit data.

The 33b cache tab verifies and previews signed EWC surface packages. It does not
admit those preview surfaces as physical driving geometry. Experimental circuit
entries are available for testing and do not promise a fully qualified driving
experience.

### Maps and routes

Open **Explore → Open map & plan route**, or select the driving minimap. Drag or
scroll to pan and zoom; with map focus, use the sticks to pan and triggers to
zoom. **Show route** fits the route and **Centre on car** restores your position.
Wider views use a low-detail map without preparing the whole journey's scenery.
Choose a destination and optional waypoints, then use **Start route and drive**.
**Back to Explore** keeps the game paused; **Cancel navigation** clears guidance.
Saved routes are available in downloaded road areas, as the map explains.

## Scenery and music downloads

The Radio-Music ZIP is an optional MP3 collection for listening outside the game.
SceneryCore, RadioRuntime and ValidationFixtures are for developers
[building from source](BUILDING.md).

See [Data services](DATA_SERVICES.md) for online coverage and optional train feeds,
and [Release status](RELEASE_STATUS.md) for testing notes.

## Updates

Open **Settings → Updates**. Choose an update now or at close, or
turn on automatic downloads. Game updates install after saving and closing;
radio updates can become available during a drive. The current song continues.
Car-pack changes take effect after restart. See [Updates](UPDATES.md) for details.
