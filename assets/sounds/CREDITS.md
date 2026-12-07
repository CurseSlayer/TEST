# Sound credits

Every sound file in this folder is **CC0 / public domain**, so it is redistributable in this public
repository. Casing, impact and ricochet sounds are not files: they are synthesised at startup in
`src/Audio/SoundSynth.cs`. That file also provides the fallback for any handling sound whose file is missing.

| Folder | Source | License |
|---|---|---|
| `guns/` | The Free Firearm Sound Library, "Prepared" set (https://opengameart.org/content/the-free-firearm-sound-library, http://freefirearmsfx.com). Single shots were sliced from the AR-15, AK-47, Carl Gustav M45, Walther PPQ, Mossberg and Tikka recordings, then converted to mono 16-bit 44.1 kHz. | CC0 |
| `foley/` | Individual events cut from full reload recordings, then converted to mono 16-bit 44.1 kHz with short fades:<br>- `magout`/`magin`/`slide`: [Handgun Reload Sound Effect](https://opengameart.org/content/handgun-reload-sound-effect) (zer0_sol).<br>- `magout`/`magin`/`charge`/`pumpback`/`pumpfwd`: [Gun reload sounds](https://opengameart.org/content/gun-reload-sounds) (SpringySpringo).<br>- `round`: [Gun Reload Sound Effects](https://opengameart.org/content/gun-reload-sound-effects) (BMacZero).<br>- `pumpback`/`pumpfwd`/`shell`: [Shotgun Reload Sound effects](https://opengameart.org/content/shotgun-reload-sound-effects).<br>- `boltopen`/`boltclose`: [2 Gun Reloads](https://opengameart.org/content/2-gun-reloads) (starninjas).<br>- `dryfire`/`selector`: [equipment clicks III](https://opengameart.org/content/equipment-clicks-iii) (LFA). | CC0 |
| `steps/` | Fantozzi's Footsteps (Grass/Sand & Stone), https://opengameart.org/content/fantozzis-footsteps-grasssand-stone. OGG files converted to mono 16-bit 44.1 kHz WAV. | CC0 |

## Local overrides

To replace a sound locally, put WAV files in `assets/sounds/override/<SoundId>/`, for example
`override/MagIn/*.wav`. The names are the `SoundId` enum in `src/Audio/AudioSystem.cs`. The folder is
git-ignored. Only use audio you have the rights to. Do not add sounds extracted from commercial games.
