using System;
using System.Text;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
// QR Model 2, version 12-L, byte mode, mask 0
class PairCode {
 const int N=65;
 int[,] grid=new int[N,N];
 static int Mul(int a,int b){
 int t=0;for(;b!=0;b>>=1){if((b&1)!=0)t^=a;a<<=1;if(a>255)a^=285;}return t;}
 static int[] Parity(int[] data){
 int[] g=new int[25];g[0]=1;int x=1;
 for(int i=0;i<24;i++){for(int j=i+1;j>0;j--)g[j]^=Mul(g[j-1],x);x=Mul(x,2);}
 int[] p=new int[24];
 foreach(int b in data){int v=b^p[0];for(int j=0;j<24;j++)p[j]=(j==23?0:p[j+1])^Mul(v,g[j+1]);}
 return p;}
 static List<int> Encode(string s){
 byte[] u=Encoding.ASCII.GetBytes(s);if(u.Length>367)throw new Exception("Profile is too long.");
 List<int> d=new List<int>{64|(u.Length>>12),(u.Length>>4)&255};int tail=u.Length&15;
 foreach(int b in u){d.Add((tail<<4)|(b>>4));tail=b&15;}d.Add(tail<<4);
 for(int i=0;d.Count<370;i++)d.Add(i%2==0?236:17);
 int[][] blocks=new int[4][],ec=new int[4][];int off=0;
 for(int i=0;i<4;i++){int len=i<2?92:93;blocks[i]=d.GetRange(off,len).ToArray();off+=len;ec[i]=Parity(blocks[i]);}
 d.Clear();foreach(var group in new[]{blocks,ec})for(int j=0;j<group[3].Length;j++)foreach(var block in group)if(j<block.Length)d.Add(block[j]);return d;}
 void Box(int x,int y,int r){
 for(int j=-r;j<=r;j++)for(int i=-r;i<=r;i++){
 if(x+i<0||x+i>=N||y+j<0||y+j>=N)continue;
 int a=Math.Max(Math.Abs(i),Math.Abs(j));grid[y+j,x+i]=(r==4?(a!=4&&a!=2):a!=1)?1:0;}}
 public PairCode(string text){
 for(int y=0;y<N;y++)for(int x=0;x<N;x++)grid[y,x]=-1;
 for(int i=0;i<N;i++)grid[6,i]=grid[i,6]=1-i%2;
 Box(3,3,4);Box(61,3,4);Box(3,61,4);
 foreach(int x in new[]{6,32,58})foreach(int y in new[]{6,32,58})if(!((x==6&&y!=32)||(y==6&&x==58)))Box(x,y,2);
 int fmt=0x77c4;
 for(int i=0;i<15;i++){
 int v=(fmt>>i)&1;
 grid[i<6?i:i<8?i+1:N-15+i,8]=v;
 grid[8,i<8?N-1-i:i==8?7:14-i]=v;}
 grid[N-8,8]=1;
 int rem=12;for(int i=0;i<12;i++)rem=(rem<<1)^((rem>>11)*0x1f25);
 for(int i=0;i<18;i++)grid[i/3,N-11+i%3]=grid[N-11+i%3,i/3]=(((12<<12)|rem)>>i)&1;
 var data=Encode(text);int k=0;bool up=true;
 for(int x=N-1;x>0;x-=2){if(x==6)x--;for(int t=0;t<N;t++){
 int y=up?N-1-t:t;for(int z=x;z>=x-1;z--){if(grid[y,z]>=0)continue;
 grid[y,z]=((data[k/8]>>(7-k%8))&1)^((z+y)%2==0?1:0);k++;}}
 up=!up;}if(k!=data.Count*8)throw new Exception("QR layout error.");}
 public string Matrix(){var s=new StringBuilder();foreach(int cell in grid)s.Append(cell);return s.ToString();}
 public BitmapSource Image(){
 const int W=438;byte[] px=new byte[W*W];
 for(int j=0;j<W;j++)for(int i=0;i<W;i++){int x=i/6-4,y=j/6-4;px[j*W+i]=(byte)(x>=0&&x<N&&y>=0&&y<N&&grid[y,x]==1?0:255);}
 return BitmapSource.Create(W,W,96,96,PixelFormats.Gray8,null,px,W);}
}
