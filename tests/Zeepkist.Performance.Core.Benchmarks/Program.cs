using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ZeepCentraal.Optikist;

Console.WriteLine(RuntimeInformation.FrameworkDescription + " / " + RuntimeInformation.ProcessArchitecture);
Console.WriteLine("Pure Core policies; these timings are not Unity frame-time measurements.");
static void Measure(string name, int count, Action work)
{
    for (int i=0; i<10; i++) work();
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long allocation = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    for (int i=0; i<count; i++) work();
    double milliseconds = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
    long bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
    Console.WriteLine($"{name}: {milliseconds/count:F4} ms/op, {bytes/count} bytes/op ({count} iterations)");
}
var scratch = new ReusableScratch<object>();
object item = new object();
Measure("Fan removal list / baseline", 100000, () => { var list=new List<object>(); for(int i=0;i<4;i++) list.Add(item); GC.KeepAlive(list); });
Measure("Fan removal list / reuse", 100000, () => { var list=scratch.Rent(); for(int i=0;i<4;i++) list.Add(item); scratch.Return(); });
string[] lines = Enumerable.Range(0, 256).Select(i => new string('x', 80)).ToArray();
Measure("Packet concatenation / baseline", 100, () => { string text=""; foreach(string line in lines) text=text+line+Environment.NewLine; GC.KeepAlive(text); });
Measure("Packet concatenation / builder", 100, () => GC.KeepAlive(ReceivedLevelText.Join(lines, Environment.NewLine)));
var candidates = Enumerable.Range(0,2000).Select(i => new CustomLightBudgetCandidate(i, (i*17)%2999, true, true, true, i%3==0 ? 6 : 1, i%5==0, i%6==0, i%9==0)).ToArray();
var work = new List<CustomLightBudgetCandidate>(candidates.Length);
var workspace = new CustomLightBudgetWorkspace();
var direct = new HashSet<int>(); var volumetric = new HashSet<int>(); var shadow = new HashSet<int>();
Action<bool> select = optimized => { work.Clear(); work.AddRange(candidates); CustomLightBudgetSelector.Select(work,48,12,12,direct,volumetric,shadow,workspace,optimized); };
Measure("Light selector / baseline", 1000, () => select(false));
Measure("Light selector / bounded", 1000, () => select(true));
Measure("Light selector / unique runtime", 1000, () => {
    work.Clear(); work.AddRange(candidates);
    CustomLightBudgetSelector.SelectUnique(work,48,12,12,direct,volumetric,shadow,workspace);
});
int[] indices = Enumerable.Range(0,4096).ToArray();
var spatialEntries = Enumerable.Range(0, 2000).Select(i => new LightSpatialEntry(i,
    new NumericBounds { Center = new NumericVector(i * 5, 0, 0), Extents = new NumericVector(10, 10, 10) })).ToArray();
var spatial = new LightSpatialIndex(); spatial.Rebuild(spatialEntries);
var spatialResults = new HashSet<int>();
var frustum = new NumericViewer {
    P0 = new NumericPlane { Normal = new NumericVector(1, 0, 0), Distance = 100 },
    P1 = new NumericPlane { Normal = new NumericVector(-1, 0, 0), Distance = 100 },
    P2 = new NumericPlane { Normal = new NumericVector(0, 1, 0), Distance = 100 },
    P3 = new NumericPlane { Normal = new NumericVector(0, -1, 0), Distance = 100 },
    P4 = new NumericPlane { Normal = new NumericVector(0, 0, 1), Distance = 100 },
    P5 = new NumericPlane { Normal = new NumericVector(0, 0, -1), Distance = 100 } };
Measure("Light visibility / full scan", 1000, () => { spatialResults.Clear(); foreach (var entry in spatialEntries) if (NumericalPolicy.Intersects(entry.Bounds, frustum, out _)) spatialResults.Add(entry.Id); });
Measure("Light visibility / static bounds tree", 1000, () => { spatialResults.Clear(); spatial.Query(frustum, spatialResults); });
var freeList = new List<int>(4096); var fifo=new IndexedFifo<int>(); int queueChecksum=0;
Measure("Particle free queue / front removal", 1000, () => { freeList.Clear(); freeList.AddRange(indices); int total=0; while(freeList.Count!=0) { total+=freeList[0]; freeList.RemoveAt(0); } queueChecksum=total; });
Measure("Particle free queue / FIFO", 1000, () => { freeList.Clear(); freeList.AddRange(indices); fifo.Capture(freeList); int total=0; while(fifo.Count!=0) { total+=fifo.Peek(0); fifo.RemoveAt(0); } queueChecksum=total; });
Console.WriteLine("Queue checksum: " + queueChecksum);
var numeric = Enumerable.Range(0,2048).Select(i => new NumericCandidate {
    Id=i,Work=NumericWork.Lod,Scale=1,Bounds=new NumericBounds {Center=new NumericVector(i,0,0),Extents=new NumericVector(1,1,1)} }).ToArray();
var viewers = new[] {new NumericViewer {Position=new NumericVector(0,0,0)},new NumericViewer {Position=new NumericVector(500,0,0)}};
var distances=new NumericResult[numeric.Length];
Measure("Numerical kernel / serial",1000,()=> { for(int i=0;i<numeric.Length;i++) distances[i]=NumericalPolicy.Evaluate(numeric[i],viewers); });
Measure("Numerical kernel / managed Parallel.For",1000,()=>Parallel.For(0,numeric.Length,i=>distances[i]=NumericalPolicy.Evaluate(numeric[i],viewers)));
var sources = Enumerable.Range(0,10000).Select(i => new StaticMeshSourceSnapshot {
    SourceIndex=i, RendererId=10000-i, VertexCount=1000, Key=new StaticMeshGroupKey(i%11, i%7, 1,0,0,"Untagged",default),
    Transform=new NumericMatrix {M00=1,M11=1,M22=1,M33=1,M03=i} }).ToArray();
Measure("Mesh preparation / synchronous", 30, () => GC.KeepAlive(StaticMeshPreparation.Prepare(sources,4,64,default)));
var workers = new MeshPreparationWorkers(Environment.ProcessorCount);
for(int i=0;i<10;i++) workers.RunAsync(()=>StaticMeshPreparation.Prepare(sources,4,64,default),default).GetAwaiter().GetResult();
double dispatch=0, total=0;
for(int i=0;i<30;i++) {
    var watch=Stopwatch.StartNew();
    var task=workers.RunAsync(()=>StaticMeshPreparation.Prepare(sources,4,64,default),default);
    dispatch+=watch.Elapsed.TotalMilliseconds;
    GC.KeepAlive(task.GetAwaiter().GetResult());
    total+=watch.Elapsed.TotalMilliseconds;
}
Console.WriteLine($"Mesh preparation / worker: {dispatch/30:F4} ms main-thread dispatch, {total/30:F4} ms total completion (30 iterations; snapshot acquisition/native mesh creation excluded)");
