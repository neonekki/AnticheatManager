# Rules for agents

## Do not touch NX / XD behavior

NX/XD follows the profile: BIOS `On` turns it on, BIOS `Off` turns it off. The manual NX switch and **All On** / **All Off** also change it. The owner chose this.

- Do not change, remove, guard or add warnings to this behavior, even if it looks unsafe or a refactor passes through it.
- This covers `BiosSetting.Nx`, `PresetDefinition.BiosChanges`, `NxPatterns` and the NX switch in the UI.
- Change it only when the owner asks for an NX change in the current conversation. Otherwise, mention concerns in the reply and leave the code alone.
