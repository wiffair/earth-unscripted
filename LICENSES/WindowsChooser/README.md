# Windows graphics chooser runtime notices

The Beta35 Windows chooser was cross-compiled from the project C source using the official Zig0.15.2 x86_64-windows-gnu target. Its build receipt records the exact compiler archive, command, source inputs and binary hash. The compiler and its caches are not game dependencies.

Retain these notices beside every distribution of that chooser. Zig-LICENSE.txt and MinGW-w64-COPYING.txt are unchanged upstream files. CRT-SOURCE-NOTICES.txt retains original copyright/licence comment blocks from the bundled CRT sources; its scope can exceed the functions linked into this executable. notice-pins.json binds those source files and generated notice bytes. Existing Unity, world-worker and update-installer notices remain required separately.

Prepared outside the frozen build checkouts. Final Windows package inclusion must be verified before delivery. This record does not claim Windows execution or a completed public-source licence audit.
