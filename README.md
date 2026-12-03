# ilomilo (mobile): Recompilation

Hi there!

This is a static recompilation of [ilomilo mobile](https://web.archive.org/web/20101111023408/http://blog.ilomilo.com/2010/11/ilomilo-released-for-windows-phone-7/), using MonoGame. As it was only released for the Windows Phone, and with the OS being dead and the store being closed down, it was considered dead media. Not anymore :)

This is a mobile-to-mobile project, meaning the only targeted platforms are Android and iOS. There isn't much sense in porting it to others, as this version of the game is very scaled down in terms of content. Fewer levels, no Autumn Tale DLC, no minigames, no gallery, reduced visual effects, and a touch/phone-focused interface. If you are on Windows, check [ilomilo plus](https://apps.microsoft.com/detail/9wzdncrfhw7p?hl=en-US). If you are on Xbox One / Series, check the [backwards-compatible game](https://www.xbox.com/en-US/games/store/ilomilo/c3s8zqh9zv50).

If you want a port for different platforms, I would suggest waiting for (or starting!) a recompilation project of one of those feature-complete versions. For reference, ilomilo plus is the definitive edition, so I would go there. However, since we are under the GPL-2.0 license, you are also absolutely free to fork this repository and adapt it away. MonoGame supports basically everything, so it should be a somewhat straightforward port, other than adjusting for the platform-specific controls and graphics schemes.

## Enhancements

- **Phone native resolution:** The game will adapt to your phone in landscape mode. None of those pesky black bars!
- **Smoother menus:** Transitions, loading screens, and other interface animations were sometimes capped at 10 FPS. I've raised them to the phone's default refresh rate. Gameplay stays at the original framerate, as increasing it messes with the game speed.
- **Higher in-game resolution:** This improves the presentation, though the original low-resolution textures still limit visual detail.
- **HD Textures and enhanced audio:** Saved the best for last! You can import assets from either the Xbox 360 or PC packages. This is the recommended way to play, as the original files are very low quality.

## How to run

Download and install the package for your phone from the [releases section](https://github.com/gabrielofavero/ilomilo-mobile-recompilation/releases). Have your game files on your phone for the first launch. On import, your alternatives are:

- **File picker:** Tap **Choose XAP** and select your game XAP. You can also tap **Choose Textures** to pick one optional package. Tap **Begin Import** when ready.
- **Folders:** On iOS, open **Files**, then **On My iPhone** or **On My iPad**, and copy your files directly into **ilomilo**. On Android, copy them directly into `Android/data/org.ilomilo.recompilation/files/Documents/`. If the folder is missing, launch ilomilo once. If the installer is already open, tap **Rescan Documents**.

Now, about the assets:

- For the base game, use the **ilomilo v1.2.0.0 XAP**. When using the folder scan, place one file with the `.xap` extension in the folder.
- For Xbox 360 enhancements, use the original XBLA package file. You can also put the *Autumn Tale* DLC package file alongside it for two more textures and the Autumn Attic track.
- For PC enhancements, open the installed **ilomilo Plus** game folder (`Microsoft.Ilomilo_1.1.43.0`) and create a ZIP with its `data` folder at the root, so the archive contains paths such as `data/gfx/textures/`. You can give the ZIP any name.

The PC and Xbox 360 textures are of the same quality, and their asset coverage is practically identical. Both packages can also supply enhanced music and sound effects on Android and iOS. Choose whichever version is easier for you to obtain.

To add enhancements after the first install, copy the optional package into the same app folder, fully close and reopen ilomilo, and tap **Import** when prompted. You can delete the source package after it finishes.

## How is content handled?

This project does not include proprietary game code or assets. The iOS and Android packages work as an installer and launcher. There is no proprietary content inside.

The only artwork we have in this project is the app icon. It is not the original Windows Phone 7 asset, but rather an AI recreation of the 64×64 Xbox 360 icon.

## Project status and future support

At this moment in time, I consider the project to be done, as it is fully ported to the target platforms and playable from start to finish. I plan, however, to provide support with bug fixes in case anyone finds issues. If that's your case, please go to the [issues section](https://github.com/gabrielofavero/ilomilo-mobile-recompilation/issues) and I'll work on it when possible.

## Was AI used?

Yes. This is an AI-assisted project, with manual changes and my own software development work throughout.
