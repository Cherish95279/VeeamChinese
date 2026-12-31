# Stage 3 review and regression scope

This patch changes runtime translation behavior only. It does not change the installer or Veeam installation files.

## Source changes

- `WpfTranslation.cs`
  - Recursively clones child bindings inside `MultiBinding` and `PriorityBinding`.
  - Refuses partial cloning when a child `BindingBase` type is not supported; the original binding is left intact.
  - Preserves the `MultiBinding.ValidatesOnNotifyDataErrors` setting.
  - Does not wrap `TwoWay` or `OneWayToSource` bindings, or `Default` bindings whose target dependency property binds two-way by default. This prevents translated display text from being sent back to a Veeam model.
  - Preserves the no-converter `MultiBinding` behavior for a single child and returns `UnsetValue` for unsupported multi-value conversion rather than inventing a joined value.
- `ChineseHook.cs`
  - Tracks pending WinForms forms by object identity instead of a potentially colliding runtime hash integer.
  - Uses bounded `SendMessageTimeout` calls for native dialog text reads/writes, validates window handles and process ownership, and catches errors inside the callback boundary.
- `ScheduleComboTranslation.cs`
  - Reapplies owner drawing if Veeam resets `DrawMode`.
  - Rolls back event-handler and draw-mode changes if setup fails.
- Tests
  - `VeeamChineseFixture.cs` now includes MultiBinding, PriorityBinding, child-binding independence, and TwoWay safety checks.
  - `ScheduleLookupRegression.cs` simulates Veeam resetting the schedule combo's draw mode and verifies that owner drawing is reattached.

## Verification limits

- The normal `scripts/build.ps1` compiles the production hook and installer; it does not compile or run the regression fixtures.
- This patch has not been compiled with the user's Windows .NET Framework compiler in this environment. The next required step is a production build on the user's Windows machine.
- The fixture that loads actual Veeam controls requires the matching Veeam 13.1.2 installation and a Windows interactive desktop. It must be run separately from the production build.
- Native-dialog cross-thread behavior is bounded but still needs a Windows runtime smoke test. This patch does not claim to prove all dialog implementations are safe.
- No installer was run and no Veeam installation directory was modified as part of this patch preparation.
