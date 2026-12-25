namespace Quantum {
  using System;
  using NUnit.Framework;
  using NUnit.Framework.Interfaces;

  /// <summary>
  /// Applied to the test assembly (<c>Program.cs</c>): around every test, binds Quantum's log to the test output and
  /// fails the test on an unexpected <c>Log.Error</c> or <c>Log.Exception</c>, or on an announced error that was not
  /// logged (<see cref="QuantumTestLog"/>).
  /// </summary>
  [AttributeUsage(AttributeTargets.Assembly)]
  public sealed class QuantumTestLogCheckAttribute : Attribute, ITestAction {
    public ActionTargets Targets => ActionTargets.Test;

    public void BeforeTest(ITest test) {
      QuantumTestLog.BeginTest(TestContext.Out);
    }

    public void AfterTest(ITest test) {
      var failure = QuantumTestLog.EndTest();
      if (failure != null) {
        NUnit.Framework.Assert.Fail(failure); // Quantum.Assert hides NUnit's Assert in this namespace
      }
    }
  }
}
