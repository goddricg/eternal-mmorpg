using System;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
namespace Eternal.Shared {
public sealed class City {
 public const string Name="Redweir_City";
 public const string ModeFlag="--redweir-gameplay";
 public const string ApprovedHash="e90289c67b67e9ba0f7da5eabb6a277483f30850edc7cb601cae33bd13b0ab81";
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
 // The baked mask includes clearance for the feet, bridge rails and solid footprints.
 public bool Walkable(int i,int j) =>
    (uint)i < (uint)nx && (uint)j < (uint)nz && (bits[j*nx+i]&64)!=0;

 public bool Contains(Vector2 p) =>
    p.X>=x && p.Y>=z && p.X<x+nx*s && p.Y<z+nz*s &&
    Walkable((int)((p.X-x)/s),(int)((p.Y-z)/s));

 // Visit every crossed cell. A diagonal must clear both sides of a corner.
 bool Trace(Vector2 a,Vector2 b){
   if(!Contains(a)||!Contains(b))return false;
   double u=((double)a.X-x)/s,v=((double)a.Y-z)/s;
   int i=(int)u,j=(int)v,endI=(int)(((double)b.X-x)/s),endJ=(int)(((double)b.Y-z)/s);
   int di=Math.Sign(endI-i),dj=Math.Sign(endJ-j);
   double dx=Math.Abs((double)b.X-a.X)/s,dz=Math.Abs((double)b.Y-a.Y)/s;
   double toX=di>0 ? i+1-u : u-i, toZ=dj>0 ? j+1-v : v-j;
   while(i!=endI || j!=endJ){
     double tx=i==endI ? double.PositiveInfinity : toX*dz;
     double tz=j==endJ ? double.PositiveInfinity : toZ*dx;
     if(tx==tz && (!Walkable(i+di,j)||!Walkable(i,j+dj)))return false;
     if(tx<=tz){ i+=di; toX++; }
     if(tz<=tx){ j+=dj; toZ++; }
     if(!Walkable(i,j))return false;
   }
   return true;
 }
 public bool Clear(Vector2 a,Vector2 b){
   if(!Trace(a,b))return false;
   if(a==b)return true;
   float distance=Vector2.Distance(a,b);
   int n=(int)Math.Ceiling(distance/(s*.5f));
   float prev=Y(a);
   for(int i=1;i<=n;i++){
     float height=Y(a+(b-a)*((float)i/n));
     if(Math.Abs(height-prev)>.5f*distance/n+.00002f)return false;
     prev=height;
   }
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
