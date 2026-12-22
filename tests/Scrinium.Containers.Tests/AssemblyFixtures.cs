using Scrinium.Containers.Tests;

// One container per service per test run, started by the first test that needs it.
[assembly: AssemblyFixture(typeof(PostgresFixture))]
[assembly: AssemblyFixture(typeof(SolrFixture))]
[assembly: AssemblyFixture(typeof(OpenSearchFixture))]
[assembly: AssemblyFixture(typeof(SeaweedFsFixture))]
[assembly: AssemblyFixture(typeof(GotenbergFixture))]
[assembly: AssemblyFixture(typeof(TikaFixture))]