# ilomilo (mobile): Recompilation

Welcome!

This project statically recompiles the [Windows Phone 7 version of ilomilo](https://web.archive.org/web/20101111023408/http://blog.ilomilo.com/2010/11/ilomilo-released-for-windows-phone-7/). The strategy is porting the original XNA code into MonoGame. The target platforms are iOS, Android, and Meta Quest 2/3 (VR/XR).

This version in particular was considered dead media, as it's the only version you can no longer buy in any store, and it was made for a mobile platform that's been defunct for almost a decade. So... not dead anymore :)

## Some possible questions

### Why am I recompiling from WP7? Why not 360 or PC?
Honestly, gain and scope. This is the only version that uses XNA, which is light years easier to recompile compared to something like rexglue for the 360.

Recompiling the PC version would be the dream, as it is the most feature-complete and supports all input types, but it is a 32-bit Windows 8 game. It's simply more work than I want to take on.

On the brightside, this version is light by nature, so it can work well even on weak devices.

### Why no PC/Console port?
The WP7 version is very scaled down. Fewer levels, less content and all. I don't want to spend the extra time fine-tuning versions that will probably disappoint on full-fledged gaming devices for being pocket-sized.

But honestly, since it's built on MonoGame, you can port to other platforms without massive adjustments! Feel free to fork this away and work on your iterations, as the [GPL v2 license](LICENSE) I chose fully allows for it.

Oh, if you are on Windows, [ilomilo Plus](https://apps.microsoft.com/detail/9wzdncrfhw7p) is still available and, again, is the best version to play this game. If you are on Xbox One or Series, [ilomilo 360](https://www.xbox.com/en-us/games/store/ilomilo/C3S8ZQH9ZV50) is there as well. And finally, if you are on a Xenia-compatible device, the compatibility is great.

### Why VR? Why not PCVR?
This game is somewhat straightforward to port to VR, as it's one of those games that benefit a lot from a top-down view like with LEGO Dimensions, Lucky Scape, or Humanity. As for PCVR, it's a question of scope again. It would require a Windows port and another platform to maintain, while standalone is basically a modified android version. Buuut once again, feel free to fork it and adapt!

## Enhancements

On mobile, you won't see any new features if you compare to the original version. You can expect, however, adaptations for modern devices. Aspect ratio is no longer locked and texture swapping with the other versions is possible. So you can get a higher resolution and higher quality game compared to the original.

On VR, the different POV itself is the enhancement lol

## How to run

When available, you will be able to download the packages on the releases section. Once installed, you'll follow the in game instructuctions to point to the official assets. And of course, no original asset is present on the packages themselves.

Keep in mind we are using **ilomilo v1.2.0.0 XAP** as the base game. Different versions are untested and probably won't work.

## How is content handled?

No original game assets or code are included in this project. As with most respectable projects, this game only works when you provide the official assets.

## Project status and future support

The iOS port is complete. Android is in Stage 11 after passing the emulator and Quest flat-panel smoke tests. The standalone Quest VR port follows. Use Issues to report bugs. [Platform plans](docs/plans/README.md)

## Was AI used?

Yes. This is an AI-assisted project. I also make changes manually and apply my own software development skills throughout the process.
