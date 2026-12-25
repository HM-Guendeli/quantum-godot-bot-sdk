// Runs every NUnit test of this assembly with NUnitLite: dotnet run [-- <NUnitLite options>].
// The exit code is the number of failed tests (0 = all passed).
// Quantum's log goes to the test output; an unexpected Log.Error or Log.Exception fails the test (Log/QuantumTestLog.cs).
// Quantum's static type registry is initialized once before any test, as Unity does at load, so a test that builds
// prototypes before its first Frame (ComponentPrototypeSet.FromArray) works alone and in any order.
[assembly: Quantum.QuantumTestLogCheck]

Quantum.QuantumTestLog.Initialize();
Quantum.Frame.InitStatic();
return new NUnitLite.AutoRun(typeof(Program).Assembly).Execute(args);
