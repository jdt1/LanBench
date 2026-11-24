using LanBench.Core;
using System.Text.Json;
var results = await SelfTests.RunAsync();
foreach (var result in results) Console.WriteLine($"{(result.Passed ? "PASS" : "FAIL")} {result.Name}: {result.Detail}");
if (args.Length > 0) await File.WriteAllTextAsync(args[0], JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
return results.All(r => r.Passed) ? 0 : 1;
