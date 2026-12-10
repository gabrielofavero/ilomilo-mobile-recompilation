# ilomilo (mobile): Recompilation

Hi there!

This is a static recompilation of [ilomilo mobile](https://web.archive.org/web/20101111023408/http://blog.ilomilo.com/2010/11/ilomilo-released-for-windows-phone-7/), using MonoGame and targeting Android, iOS, and Meta Quest 2, 3, and 3S. Since it was only released for Windows Phone, and the OS is no longer supported / the store has closed, it was considered lost media. Not anymore :)

Please note that this version of the game is scaled down in terms of content. Fewer levels, no minigames, no gallery, reduced visual effects, and a touch/phone-focused interface. If you are on Windows, check [ilomilo plus](https://apps.microsoft.com/detail/9wzdncrfhw7p?hl=en-US), as it is the best way of playing the game and it's still available to this day. If you are on Xbox One / Series, check the [backwards-compatible game](https://www.xbox.com/en-US/games/store/ilomilo/c3s8zqh9zv50).

For other platforms, I suggest waiting for (or starting!) a recompilation project based on one of those feature-complete versions. ilomilo Plus is the definitive edition, so I recommend that version. You can also try to use a compatibility layer to play the Windows version on Linux / macOS.

Since this project is licensed under GPL-2.0, you are free to fork this repository and adapt it for your needs. MonoGame supports many platforms, so porting should be fairly straightforward, aside from adjusting the platform-specific controls and graphics settings.

## Enhancements

### General

- **Smoother menus:** Transitions, loading screens, and other interface animations were sometimes capped at 10 FPS. I've raised them to the phone's default refresh rate.
- **Smoother gameplay:** You can configure the FPS limit on gameplay via settings. By default, it's 30 on mobile and unlocked on VR.
- **Higher in-game resolution:** This improves the presentation, though the original low-resolution textures still limit visual detail.
- **HD textures and enhanced audio:** Saved the best for last! You can import assets from either the Xbox 360 or PC packages. This is the recommended way to play, as the original files are very low quality.

### Mobile

- **Phone native resolution:** The game will adapt to your phone in landscape mode. None of those pesky black bars!
- **Accelerometer support:** Just like on Windows Phone, you can use your phone's accelerometer to tilt the camera slightly.

### Meta Quest

* **Quest controller support:** Touch overlays are hidden, and you can play the game with your controller as usual.
* **Immersive background:** The background is now rendered in 360 degrees for an immersive experience.
* **Mixed Reality on Quest 3 and 3S.** Press **X** to switch between Full VR and a color passthrough background. Quest 2 runs in Full VR.

## How to run

Download and install the package for your phone from the [releases section](https://github.com/gabrielofavero/ilomilo-mobile-recompilation/releases). Have your game files on your phone for the first launch. On import, your alternatives are:

- **File picker:** Tap **Choose XAP** and select your game XAP. You can also tap **Choose Textures** to pick one optional package. Tap **Begin Import** when ready.
- **Folders:** On iOS, open **Files**, then **On My iPhone** or **On My iPad**, and copy your files directly into **ilomilo**. On Android/Quest, copy them directly into `Android/data/org.ilomilo.recompilation/files/Documents/`. If the folder is missing, launch ilomilo once. If the installer is already open, tap **Rescan Documents**.

Now, about the assets:

- For the base game, use the **ilomilo v1.2.0.0 XAP**. When using the folder scan, place one file with the `.xap` extension in the folder.
- For importing the enhancements from the Xbox 360 version, use the original XBLA package file. You can also put the *Autumn Tale* DLC package file alongside it for two more textures and the Autumn Attic track.
- For importing the enhancements from the PC version, open the installed **ilomilo Plus** game folder (`Program Files\WindowsApps\Microsoft.Ilomilo_1.1.43.0_x86__8wekyb3d8bbwe`) and create a ZIP with its `data` folder at the root, so the archive contains paths such as `data/gfx/textures/`. You can give the ZIP any name.

The PC and Xbox 360 textures are of the same quality, and their asset coverage is practically identical. Both packages can also supply enhanced music and sound effects on Android and iOS. Choose whichever version is easier for you to obtain.

To add enhancements after the first install, copy the optional package into the same app folder, fully close and reopen ilomilo, and tap **Import** when prompted. You can delete the source package after it finishes.

## How is content handled?

This project does not include proprietary game code or assets. The iOS and Android packages work as an installer and launcher. There is no proprietary content inside.

The only artwork we have in this project is the app icon. It is not the original Windows Phone 7 asset, but rather an AI recreation of the 64×64 Xbox 360 icon.

## Project status and future support

The Android and iOS releases are playable from start to finish. The Meta Quest port runs on physical hardware and is preparing for release. [Meta Quest port](docs/runtime/quest.md)

If you run into a bug, please go to the [issues section](https://github.com/gabrielofavero/ilomilo-mobile-recompilation/issues) and I'll work on it when possible.

## Was AI used?

Yes. This is an AI-assisted project, with manual changes and my own software development work throughout.
