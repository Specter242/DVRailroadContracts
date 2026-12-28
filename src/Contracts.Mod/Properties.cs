using System.Runtime.CompilerServices;

// The DvMp part (Contracts.DvMp), which ships beside this assembly. Its two-player test (TwoPlayerTest,
// a development tool left out of a release's Contracts.DvMp.dll) reads the kiosk's desks and the
// runtime as the probe does; with the grant in every build, DvMp's harness can run that test against
// a release Contracts.dll, as the game's Mono checks access at run time.
[assembly: InternalsVisibleTo("Contracts.DvMp")]
