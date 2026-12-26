// Some tests restart the shared API, so tests never run at the same time.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]
[assembly: AssemblyFixture(typeof(MicroCommerce.IntegrationTests.AppHostFixture))]
