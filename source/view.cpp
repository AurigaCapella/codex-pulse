#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <objidl.h>
#include <gdiplus.h>
#include <uiautomation.h>
#include <string>
#include <vector>
#include <algorithm>
#include <atomic>
#include <memory>
#include <cmath>
#include <cwchar>
#include <cstdio>
using namespace Gdiplus;
using std::wstring;
using std::vector;
using Clock=ULONGLONG;
using Lookup=int(*)(const wchar_t*,int,wchar_t*,int);
constexpr UINT Update=WM_APP+5, Resume=WM_APP+6;
constexpr int FieldSize=128, CardHeight=416;
struct Values{wchar_t text[22][FieldSize]{};};
struct View{RECT area{};Values values;HWND app{};bool show=false,detail=false;};
static HWND dock,card;
static HANDLE workEvent;
static Lookup fetch;
static std::atomic_bool expanded=false,paused=false,quit=false,reconnect=false;
static View live;
static Clock leaveAt;
static HANDLE single;
static const wchar_t* cls=L"CodexTaffrail1";
static const wchar_t* name=L"Codex Taffrail";

static void rounded(Graphics& g,Brush& brush,float x,float y,float w,float h,float r){
 GraphicsPath p;float d=2*r;
 p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
 p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);
 p.CloseFigure();g.FillPath(&brush,&p);
}
static void paint(HWND win,RECT rect,bool detail){
 int w=rect.right-rect.left,h=rect.bottom-rect.top;
 if(w<=0||h<=0)return;
 BITMAPINFO bi{};auto& b=bi.bmiHeader;
 b.biSize=sizeof b;b.biWidth=w;b.biHeight=-h;b.biPlanes=1;b.biBitCount=32;
 HDC dc=CreateCompatibleDC(nullptr);void* bits=nullptr;
 auto dib=CreateDIBSection(dc,&bi,DIB_RGB_COLORS,&bits,nullptr,0);
 if(!dib){DeleteDC(dc);return;}
 auto old=SelectObject(dc,dib);
 {
  Bitmap img(w,h,w*4,PixelFormat32bppPARGB,(BYTE*)bits);
  Graphics g(&img);g.Clear(Color(0,0,0,0));g.SetSmoothingMode(SmoothingModeAntiAlias);
  float scale=detail?w/314.f:GetDpiForWindow(live.app)/96.f;g.ScaleTransform(scale,scale);
  g.SetTextRenderingHint(TextRenderingHintAntiAliasGridFit);
  auto& v=live.values.text;
  const DWORD ink=0xff80858b,fg=0xffeff1f3,muted=0xffaeb6c1,accent=0xff87d9be;
  FontFamily family(L"Segoe UI"),cn(L"Microsoft YaHei UI");
  auto label=[&](const wchar_t* s,float x,float y,float width,float height,DWORD color,float size=12,int align=0,bool bold=false){
   Font font(wcspbrk(s,L"最近一轮模型生成中已完成断缓存命有效输入出推理请求次数首字总耗时会话上下文未暂记录本地读取打开用量面板")?&cn:&family,size,bold?FontStyleBold:FontStyleRegular,UnitPixel);
   StringFormat fmt;fmt.SetAlignment((StringAlignment)align);fmt.SetLineAlignment(StringAlignmentCenter);fmt.SetTrimming(StringTrimmingEllipsisCharacter);fmt.SetFormatFlags(StringFormatFlagsNoWrap);
   SolidBrush br(color);g.DrawString(s,-1,&font,RectF(x,y,width,height),&fmt,&br);
  };
  if(!detail){
   g.Clear(Color(1,0,0,0));
   const float space=w/scale;
   const int order[]={0,17,1,2,3};
   int count=5;float widths[5];float total=0;
   Font font(&family,12,FontStyleRegular,UnitPixel);
   for(int i=0;i<count;i++){RectF m;g.MeasureString(v[order[i]],-1,&font,PointF(0,0),&m);widths[i]=m.Width+24;total+=widths[i];}
   if(total>space*1.12f){total-=widths[--count];}
   float x=std::max(0.f,(space-total)/2);
   for(int j=0;j<count;j++){
    int i=order[j];
    float len=widths[j]*std::min(1.f,space/total);
    auto st=g.Save();g.TranslateTransform(x+1,3);
    Pen pen(Color(i?ink:v[4][0]==L'1'?0xffcd883e:0xff409983),1.3f);
    pen.SetLineJoin(LineJoinRound);pen.SetLineCap(LineCapRound,LineCapRound,DashCapRound);
    if(i==17){
     g.DrawEllipse(&pen,2,2,12,4);g.DrawLine(&pen,2,4,2,12);g.DrawLine(&pen,14,4,14,12);
     g.DrawArc(&pen,2,6,12,4,0.f,180.f);g.DrawArc(&pen,2,10,12,4,0.f,180.f);
    }
    if(i==0||i==3)g.DrawEllipse(&pen,2,2,12,12);
    if(i==1){Point a[]={{2,5},{8,2},{14,5},{8,8},{2,5}},b[]={{2,8},{8,11},{14,8}},c[]={{2,11},{8,14},{14,11}};g.DrawLines(&pen,a,5);g.DrawLines(&pen,b,3);g.DrawLines(&pen,c,3);}
    if(i==2){Point a[]={{1,9},{4,9},{6,3},{9,13},{11,7},{12,9},{15,9}};g.DrawLines(&pen,a,7);}
    if(i==3){g.DrawLine(&pen,8,5,8,8);g.DrawLine(&pen,8,8,11,10);}
    g.Restore(st);label(v[i],x+18,0,len-18,22,ink,total>space?10.5f:12.f);x+=len;
   }
  }else{
   SolidBrush edge(0xff41454a),bg(0xff202327),track(0xff40464b),fill(0xff72cbb0);
   rounded(g,edge,0,0,314,CardHeight,14);rounded(g,bg,1,1,312,CardHeight-2,13);
   label(v[5],16,11,214,24,fg,15,0,true);label(v[6],226,11,72,24,accent,12,2);
   const wchar_t* titles[]={L"本轮 Token",L"有效 TPS",L"缓存命中"};
   for(int i=0;i<3;i++){
    float x=i==0?16:i==1?126:219;float width=i==0?110:i==1?85:79;
    label(titles[i],x,42,width,18,muted,12,i);
    label(v[7+i],x,60,width,25,i==2?accent:fg,wcslen(v[7+i])>10?14.f:17.f,i,true);
   }
   g.FillRectangle(&track,18,94,278,3);g.FillRectangle(&fill,18,94,278*_wtoi(v[16])/1000,3);
   const wchar_t* labels[]={L"输入 / 输出",L"推理 Token",L"命中 / 未命中",L"首字 / 总耗时",L"请求次数",L"会话上下文"};
   for(int i=0;i<6;i++){
    float y=106+23.f*i+(i==5?18:0);label(labels[i],16,y,99,22,muted);label(v[10+i],106,y,192,22,fg,12,2);
   }
   g.FillRectangle(&track,18,230,278,1);
   label(L"会话总 Token",16,262,110,22,muted);
   label(v[18],112,262,186,22,fg,12,2,true);
   g.FillRectangle(&track,18,292,278,1);
   label(L"全部会话 · 过去 24h",16,300,136,22,muted);
   label(v[19],151,300,147,22,accent,12,2,true);
   label(L"全部会话 · 最近七天",16,323,136,22,muted);
   label(v[20],151,323,147,22,fg,12,2,true);
   label(v[21],16,348,282,22,muted,11,2);
   rounded(g,track,16,374,282,29,8);
   label(L"打开用量面板",16,374,282,29,accent,12,1,true);
  }
 }
 POINT dest{rect.left,rect.top},zero{};SIZE size{w,h};BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
 UpdateLayeredWindow(win,nullptr,&dest,&size,dc,&zero,0,&blend,ULW_ALPHA);
 SelectObject(dc,old);DeleteObject(dib);DeleteDC(dc);ShowWindow(win,SW_SHOWNOACTIVATE);
}
static void fold(){
 expanded=false;leaveAt=0;ShowWindow(card,SW_HIDE);KillTimer(dock,2);
}
static void hide(){fold();ShowWindow(dock,SW_HIDE);live.show=false;}
static void drawCard(){
 auto r=live.area;double k=GetDpiForWindow(live.app)/96.;
 int x=(r.left+r.right)/2-int(157*k),y=r.top-int((CardHeight+5)*k);
 MONITORINFO m{sizeof m};GetMonitorInfo(MonitorFromRect(&r,MONITOR_DEFAULTTONEAREST),&m);
 x=std::max<int>(m.rcWork.left,std::min<int>(m.rcWork.right-int(314*k),x));
 y=std::max<int>(m.rcWork.top,y);
 paint(card,{x,y,x+int(314*k),y+int(CardHeight*k)},true);
}
static void openDashboard(){
 fold();
 if(fetch(nullptr,-3,nullptr,0)!=1)
  MessageBox(dock,L"无法启动本机面板，请检查默认浏览器和本机网络权限。",name,MB_OK|MB_ICONWARNING);
}
static LRESULT CALLBACK proc(HWND win,UINT msg,WPARAM wp,LPARAM lp){
 switch(msg){
 case WM_MOUSEACTIVATE:return MA_NOACTIVATE;
 case WM_LBUTTONDBLCLK:if(win==dock)openDashboard();return 0;
 case WM_LBUTTONDOWN:
  if(win==card){
   RECT r{};GetClientRect(card,&r);
   int y=HIWORD(lp)*CardHeight/std::max<int>(1,r.bottom);
   if(y>=374&&y<=403)openDashboard();
  }else if(win==dock){
   if(expanded)fold();else{expanded=true;SetTimer(dock,2,70,nullptr);SetEvent(workEvent);}
  }return 0;
 case WM_RBUTTONDOWN:paused=true;hide();SetEvent(workEvent);return 0;
 case Resume:if(wp){openDashboard();return 0;}paused=false;reconnect=true;SetEvent(workEvent);return 0;
 case WM_TIMER:{
  POINT p;GetCursorPos(&p);RECT r;GetWindowRect(card,&r);
  if(PtInRect(&live.area,p)||(IsWindowVisible(card)&&PtInRect(&r,p)))leaveAt=0;
  else if(!leaveAt)leaveAt=GetTickCount64();else if(GetTickCount64()-leaveAt>320)fold();
  return 0;
 }
 case Update:{
  std::unique_ptr<View> v(reinterpret_cast<View*>(lp));
  if(!v->show||paused||GetForegroundWindow()!=v->app){hide();return 0;}
  bool move=!live.show||!EqualRect(&live.area,&v->area);
  bool changed=memcmp(&live.values,&v->values,sizeof(Values))!=0;
  live=*v;if(changed||move)paint(dock,live.area,false);
  if(expanded&&live.detail&&(changed||move||!IsWindowVisible(card)))drawCard();
  if(!live.detail&&IsWindowVisible(card))fold();
  return 0;
 }
 case WM_CLOSE:PostQuitMessage(0);return 0;
 }
 return DefWindowProc(win,msg,wp,lp);
}
// All UI Automation calls run in one MTA, never on the painting thread.
template<class T> struct Ref{
 T* p=nullptr;
 Ref()=default;Ref(const Ref&)=delete;
 ~Ref(){reset();}
 T* operator->()const{return p;}
 operator bool()const{return p!=nullptr;}
 T** put(){reset();return &p;}
 void reset(T* q=nullptr){if(p)p->Release();p=q;}
 T* take(){auto q=p;p=nullptr;return q;}
};
using Element=IUIAutomationElement;
using El=Ref<Element>;
using Cond=Ref<IUIAutomationCondition>;
static wstring field(Element* e,bool clsName=false){
 BSTR raw=nullptr;
 if(clsName)e->get_CurrentClassName(&raw);else e->get_CurrentName(&raw);
 wstring s=raw?raw:L"";SysFreeString(raw);return s;
}
static bool bounds(Element* e,RECT& r){
 BOOL off=TRUE;return SUCCEEDED(e->get_CurrentIsOffscreen(&off))&&!off&&SUCCEEDED(e->get_CurrentBoundingRectangle(&r))&&!IsRectEmpty(&r);
}
struct Reader{
 Ref<IUIAutomation> u;
 Ref<IUIAutomationTreeWalker> walk;
 Cond toolbar,button,edit,items,occupied;
 El header;
 Clock renew=0;
 vector<std::pair<RECT,wstring>> rows;
 void cond(Cond& c,int type){
  VARIANT v{};v.vt=VT_I4;v.lVal=type;
  u->CreatePropertyCondition(UIA_ControlTypePropertyId,v,c.put());
 }
 bool init(){
  if(FAILED(CoCreateInstance(CLSID_CUIAutomation,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(u.put()))))return false;
  u->get_RawViewWalker(walk.put());cond(toolbar,UIA_ToolBarControlTypeId);cond(button,UIA_ButtonControlTypeId);
  cond(edit,UIA_EditControlTypeId);cond(items,UIA_ListItemControlTypeId);
  Cond image;cond(image,UIA_ImageControlTypeId);
  if(button&&image)u->CreateOrCondition(button.p,image.p,occupied.put());
  return toolbar&&edit&&items&&walk&&occupied;
 }
 template<typename F>void each(Element* root,Cond& type,F f){
  Ref<IUIAutomationElementArray> a;
  root->FindAll(TreeScope_Descendants,type.p,a.put());if(!a)return;
  int count=0;a->get_Length(&count);
  for(int i=0;i<count;i++){El e;a->GetElement(i,e.put());if(e)f(e.p);}
 }
 wstring title(HWND app,double k){
  auto now=GetTickCount64();
  if(header&&now<renew){auto s=field(header.p);if(!s.empty())return s;}
  header.reset();El root,bar;RECT a,b,c;
  u->ElementFromHandle(app,root.put());if(!root||!bounds(root.p,a))return {};
  root->FindFirst(TreeScope_Descendants,toolbar.p,bar.put());
  if(!bar||!bounds(bar.p,b)||b.top>a.top+106*k)return {};
  bar->FindFirst(TreeScope_Descendants,button.p,header.put());
  if(!header||!bounds(header.p,c)||c.left>b.left+28*k){header.reset();return {};}
  renew=now+2200;return field(header.p);
 }
 bool locate(HWND app,double k,RECT& dest){
  El root;u->ElementFromHandle(app,root.put());if(!root)return false;
  int found=0;
  each(root.p,edit,[&](Element* e){
   RECT box;if(!bounds(e,box)||field(e,true).find(L"ProseMirror")==wstring::npos)return;
   El n;walk->GetParentElement(e,n.put());
   for(int i=0;n&&i<6;i++){
    if(field(n.p,true).find(L"ComposerLayoutBody")==0){
     if(!bounds(n.p,box))return;
     int y=int(box.bottom-22*k);long l=box.left,r=box.right;
     each(n.p,occupied,[&](Element* widget){
      RECT b;if(!bounds(widget,b)||b.top>y||b.bottom<y)return;
      if(b.left<(box.left+box.right)/2)l=std::max(l,b.right);else r=std::min(r,b.left);
     });
     if(l<=box.left||r>=box.right||r-l<254*k)return;
     ++found;int width=std::min(int(334*k),int(r-l-8*k));int x=int(std::round((l+r-width)/2.0));
     dest={x,int(y-11*k),x+width,int(y+11*k)};return;
    }
    El next;walk->GetParentElement(n.p,next.put());n.reset(next.take());
   }
  });
  rows.clear();
  if(found!=1)return false;
  each(root.p,items,[&](Element* e){RECT b;if(bounds(e,b)&&b.right<=dest.left)rows.emplace_back(b,field(e));});
  return true;
 }
};
static bool isCodex(HWND h){
 if(!h)return false;
 DWORD pid=0;GetWindowThreadProcessId(h,&pid);
 auto p=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,FALSE,pid);
 if(!p)return false;
 wchar_t path[1024];DWORD n=1024;
 bool ok=QueryFullProcessImageName(p,0,path,&n)&&wcsstr(path,L"\\OpenAI.Codex_")&&(wcsstr(path,L"\\ChatGPT.exe")||wcsstr(path,L"\\Codex.exe"));
 CloseHandle(p);return ok;
}
static void sendView(const View& v){
 auto copy=new View(v);if(!PostMessage(dock,Update,0,(LPARAM)copy))delete copy;
}
static void monitor(){
 Reader reader;if(!reader.init())return;
 HWND app=nullptr;
 DWORD ownerPid=0;
 Clock nextPlace=0,nextTitle=0,expires=0,poll=0,pending=0,nextCheck=0,blank=0;
 bool shown=false,pressed=false,valid=false,wasOpen=false;
 wstring title,prior,active;
 View view;
 DWORD wait=1;
 while(!quit){
  bool wake=WaitForSingleObject(workEvent,wait)==WAIT_OBJECT_0;
  if(quit)break;
  auto now=GetTickCount64();HWND fg=GetForegroundWindow();
  DWORD currentPid=0;
  if(app)GetWindowThreadProcessId(app,&currentPid);
  bool lost=app&&(!currentPid||currentPid!=ownerPid);
  bool resume=reconnect.exchange(false);
  if(lost||resume){
   if(shown)sendView({});
   app=nullptr;ownerPid=0;paused=false;shown=valid=pressed=wasOpen=false;
   nextPlace=nextTitle=expires=poll=pending=blank=0;
   title.clear();prior.clear();active.clear();view={};
   reader.header.reset();reader.rows.clear();reader.renew=0;
   fetch(nullptr,-1,nullptr,0);
  }
  if(fg&&fg!=app&&isCodex(fg)){
   DWORD pid=0;GetWindowThreadProcessId(fg,&pid);
   if(pid!=ownerPid)paused=false;
   if(shown)sendView({});
   app=fg;ownerPid=pid;reader.header.reset();reader.rows.clear();reader.renew=0;
   nextTitle=nextPlace=pending=expires=poll=0;
   active.clear();title.clear();prior.clear();valid=shown=wasOpen=false;view={};
  }
  if(paused||!app||fg!=app){
   if(shown){sendView({});shown=false;}
   if(paused&&!active.empty())fetch(nullptr,-1,nullptr,0);
   active.clear();title.clear();pending=0;valid=false;nextTitle=nextPlace=0;reader.header.reset();
   wait=paused?850:300;continue;
  }
  wait=35;double k=GetDpiForWindow(app)/96.;
  bool edge=(GetAsyncKeyState(VK_LBUTTON)&0x8000)!=0;
  if(edge&&!pressed){
   POINT pt;GetCursorPos(&pt);
   for(auto& row:reader.rows)if(PtInRect(&row.first,pt)&&!row.second.empty()&&row.second!=title){
    pending=now+1800;prior=title;nextTitle=0;break;
   }
  }
  pressed=edge;
  if(now>=nextTitle||wake){title=reader.title(app,k);nextTitle=now+90;}
  if(!title.empty()&&title!=prior)pending=0;
  auto id=now<pending?wstring():title;
  bool change=id!=active;
  if(change){
   active=id;poll=0;blank=now;view.detail=false;view.values={};
   wcscpy_s(view.values.text[17],L"—");
   for(int i=0;i<4;i++)wcscpy_s(view.values.text[i],L"—");
   if(shown)sendView(view);
   nextPlace=0;
  }
  bool open=expanded&&!change;
  bool dirty=change||wake||open!=wasOpen;wasOpen=open;
  if(now>=nextPlace){
   RECT loc{};
   if(reader.locate(app,k,loc)){
    if(!valid||!EqualRect(&loc,&view.area))dirty=true;
    view.area=loc;valid=true;expires=now+2200;
   }else if(now>=expires)valid=false;
   nextPlace=now+(valid?750:(title.empty()?1000:350));
  }
  if(!valid||active.empty()){
   if(shown&&(!valid||now-blank>1500)){sendView({});shown=false;}
   if(!valid)wait=180;
   continue;
  }
  if(now>=poll||dirty||!shown){
   int status=fetch(active.c_str(),open?1:0,&view.values.text[0][0],FieldSize);
   poll=now+2200;
   if(status!=1){if(shown)sendView({});shown=false;wait=400;continue;}
   if(reader.title(app,k)!=active){nextTitle=0;continue;}
   view.app=app;view.show=true;view.detail=open;sendView(view);shown=true;
  }
 }
}
static DWORD WINAPI worker(void*){
 CoInitializeEx(nullptr,COINIT_MULTITHREADED);
 monitor();CoUninitialize();return 0;
}
static void CALLBACK changed(HWINEVENTHOOK,DWORD,HWND,LONG,LONG,DWORD,DWORD){SetEvent(workEvent);}
extern "C" int RunPanel(Lookup fn,int showDashboard){
 fetch=fn;
 single=CreateMutex(nullptr,FALSE,L"Local\\CodexTaffrail1Singleton");
 if(GetLastError()==ERROR_ALREADY_EXISTS){
  auto existing=FindWindow(cls,name);if(existing)PostMessage(existing,Resume,showDashboard,0);return 0;
 }
 SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
 GdiplusStartupInput input;ULONG_PTR token;GdiplusStartup(&token,&input,nullptr);
 WNDCLASS wc{};wc.style=CS_DBLCLKS;wc.hInstance=GetModuleHandle(nullptr);wc.lpfnWndProc=proc;wc.lpszClassName=cls;wc.hCursor=LoadCursor(nullptr,IDC_HAND);
 RegisterClass(&wc);
 const DWORD style=WS_EX_LAYERED|WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE|WS_EX_TOPMOST;
 dock=CreateWindowEx(style,cls,name,WS_POPUP,0,0,0,0,nullptr,nullptr,wc.hInstance,nullptr);
 card=CreateWindowEx(style,cls,L"Codex Taffrail Details",WS_POPUP,0,0,0,0,dock,nullptr,wc.hInstance,nullptr);
 if(!dock||!card)return 1;
 workEvent=CreateEvent(nullptr,FALSE,FALSE,nullptr);
 fetch(nullptr,-2,nullptr,0);
 if(showDashboard)PostMessage(dock,Resume,1,0);
 auto hook=SetWinEventHook(EVENT_SYSTEM_FOREGROUND,EVENT_SYSTEM_FOREGROUND,nullptr,changed,0,0,WINEVENT_OUTOFCONTEXT|WINEVENT_SKIPOWNPROCESS);
 auto thread=CreateThread(nullptr,0,worker,nullptr,0,nullptr);
 MSG msg;while(GetMessage(&msg,nullptr,0,0)>0){TranslateMessage(&msg);DispatchMessage(&msg);}
 quit=true;SetEvent(workEvent);WaitForSingleObject(thread,2000);UnhookWinEvent(hook);
 DestroyWindow(card);DestroyWindow(dock);GdiplusShutdown(token);return 0;
}
