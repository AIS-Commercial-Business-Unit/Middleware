using DocumentListFunctions.Infrastructure.Accumulator;
using DocumentListFunctions.Infrastructure.Artemis;
using DocumentListFunctions.Infrastructure.Mongo;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication()
    .ConfigureServices((context, services) =>
    {
        services.AddApplicationInsightsTelemetryWorkerService();
        services.ConfigureFunctionsApplicationInsights();

        var mongoCs = context.Configuration.GetConnectionString("MongoDB") ?? "mongodb://localhost:27017";
        services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoCs));
        services.AddSingleton<IDocumentListRequestRepository>(sp =>
            new MongoDocumentListRequestRepository(sp.GetRequiredService<IMongoClient>(), "prs_appraisal"));

        var sqlCs = context.Configuration.GetConnectionString("SqlAccumulator")
            ?? throw new InvalidOperationException("ConnectionStrings:SqlAccumulator is required.");
        services.AddSingleton<IAccumulatorRepository>(_ => new AccumulatorRepository(sqlCs));

        services.AddSingleton<IArtemisAdapter, ArtemisAdapter>();

        // Named HttpClient used by the Artemis reply listener to POST parts to the accumulator endpoint.
        services.AddHttpClient("AccumulatorClient", (sp, client) =>
        {
            var baseUrl = context.Configuration["AccumulatorBaseUrl"] ?? "http://localhost:7072";
            client.BaseAddress = new Uri(baseUrl);
        });

        // Adapted listener: receives Artemis replies, POSTs each part to the accumulator Function endpoint.
        services.AddHostedService<DocumentListArtemisReplyListener>();
    })
    .Build();

await host.Services.GetRequiredService<IAccumulatorRepository>().EnsureCreatedAsync();

host.Run();
