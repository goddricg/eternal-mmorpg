using System;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
namespace Eternal.Shared {
public sealed class City {
 public const string Name="Redweir_City";
 public const string ModeFlag="--redweir-gameplay";
 public const string ApprovedHash="a3a93cb3884966155cd544926101ca733307be5b9bd2898939cd4bab562d3fd6";
 public static readonly City Active=LoadApproved();
 // The shipped city always joins with normal authentication; legacy regression
 // flags remain available to the original, non-city command line.
 public static bool IsIncompatibleLaunchArgument(string arg) {
  if(arg==null || !arg.StartsWith("--",StringComparison.Ordinal))return false;
  int separator=arg.IndexOfAny(new[]{'=',':'},2);
  string key=(separator>=0 ? arg.Substring(0,separator) : arg).ToLowerInvariant();
  switch(key) {
   case "--world-test":
   case "--mp-test":
   case "--mp-role":
   case "--auth-test":
   case "--auth-user":
   case "--auth-pass":
   case "--auth-char":
   case "--auth-mode":
   case "--monster-test":
   case "--exp-test":
   case "--combat-test":
   case "--loot-test":
   case "--inv-test":
   case "--legacy-test":
   case "--session-test":
   case "--market-slice":
   case "--allow-legacy-unauth":
    return true;
   default: return false;
  }
 }
 static City LoadApproved() {
  if(Array.IndexOf(Environment.GetCommandLineArgs(),ModeFlag)<0)return null;
  var inputs=Environment.GetCommandLineArgs();
  if(Array.FindAll(inputs,arg=>arg==ModeFlag).Length!=1)throw new InvalidDataException("One Redweir mode flag required");
  string path=Environment.GetEnvironmentVariable("RE_PROFILE");
  if(string.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path)||Environment.GetEnvironmentVariable("RE_HASH")!=ApprovedHash)
   throw new InvalidDataException("Exact Redweir profile required");
  return new City(path);
 }
 public readonly string Hash;
 public readonly int nx,nz;
 public readonly float x,z,s;
 public readonly Vector2 spawn;
 public readonly float[] heights;
 public readonly byte[] bits;
 public readonly Vector2[][] valid,wall,water;
 City(string f){
  var b=File.ReadAllBytes(f);
  using(var sha=SHA256.Create())Hash=BitConverter.ToString(sha.ComputeHash(b)).Replace("-","").ToLowerInvariant();
  if(Hash!=ApprovedHash)throw new InvalidDataException("revision mismatch");
  using(var rd=new BinaryReader(new MemoryStream(b))){
   if(new string(rd.ReadChars(5))!="RE003")throw new InvalidDataException();
   nx=rd.ReadInt32();nz=rd.ReadInt32();x=rd.ReadSingle();z=rd.ReadSingle();s=rd.ReadSingle();
   spawn=new Vector2(rd.ReadSingle(),rd.ReadSingle());
   heights=new float[(nx+1)*(nz+1)];Buffer.BlockCopy(rd.ReadBytes(heights.Length*4),0,heights,0,heights.Length*4);
   bits=rd.ReadBytes(nx*nz);valid=Read(rd);wall=Read(rd);water=Read(rd);
   if(rd.BaseStream.Position!=b.Length||!Clear(spawn,spawn))throw new InvalidDataException();
  }
 }
 static Vector2[][] Read(BinaryReader rd){
  var arr=new Vector2[rd.ReadInt32()][];
  for(int i=0;i<arr.Length;i++){var r=arr[i]=new Vector2[rd.ReadInt32()];for(int j=0;j<r.Length;j++)r[j]=new Vector2(rd.ReadSingle(),rd.ReadSingle());}
  return arr;
 }
 public float Y(Vector2 p){
  float u=(p.X-x)/s,v=(p.Y-z)/s;int i=(int)u,j=(int)v;
  if(i<0||i>=nx||j<0||j>=nz)throw new ArgumentOutOfRangeException();
  u-=i;v-=j;int a=i+j*(nx+1),b=a+nx+1;
  return u+v<=1?heights[a]*(1-u-v)+heights[a+1]*u+heights[b]*v:
     heights[b+1]*(u+v-1)+heights[a+1]*(1-v)+heights[b]*(1-u);
 }
 static double Side(Vector2 a,Vector2 b,Vector2 p)=>(double)(b.X-a.X)*(p.Y-a.Y)-(double)(b.Y-a.Y)*(p.X-a.X);
 public bool Clear(Vector2 a,Vector2 b){
   bool inside=false;
   float xmin=Math.Min(a.X,b.X),xmax=Math.Max(a.X,b.X),ymin=Math.Min(a.Y,b.Y),ymax=Math.Max(a.Y,b.Y);
   foreach(var loop in valid)for(int i=1;i<loop.Length;i++){
    var p=loop[i-1];var q=loop[i];
    if((p.Y>a.Y)!=(q.Y>a.Y) && (Side(p,q,a)>0)==(q.Y>p.Y))inside=!inside;
    if((p.X<xmin&&q.X<xmin)||(p.X>xmax&&q.X>xmax)||(p.Y<ymin&&q.Y<ymin)||(p.Y>ymax&&q.Y>ymax))continue;
    if(Side(a,b,p)*Side(a,b,q)<=0 && Side(p,q,a)*Side(p,q,b)<=0)return false;
   }
   if(!inside)return false;
   int n=(int)Math.Ceiling(Vector2.Distance(a,b)/(s*.5f));float prev=Y(a);
   for(int i=1;i<=n;i++){float h=Y(Vector2.Lerp(a,b,(float)i/n));if(Math.Abs(h-prev)>.5f*Vector2.Distance(a,b)/n+.00002f)return false;prev=h;}
   return true;
 }
 public bool Reach(Vector2 p){
  int a=(int)((p.X-x)/s),b=(int)((p.Y-z)/s);
  for(int i=Math.Max(a-2,0);i<=Math.Min(a+2,nx-1);i++)for(int j=Math.Max(b-2,0);j<=Math.Min(b+2,nz-1);j++)
   if((bits[j*nx+i]&64)!=0&&Clear(p,new Vector2(x+(i+.5f)*s,z+(j+.5f)*s)))return true;
  return false;
 }
}
}
