// SPDX-License-Identifier: GPL-3.0-only
// Isolated debug builds only. Operate AndroidX's visible rows and read the live decoder.
package dev.androiddesk.qa;
import android.app.*;
import android.os.*;
import android.content.*;
import android.view.*;
import android.widget.*;
import java.lang.reflect.*;
import java.util.*;
import java.util.concurrent.atomic.AtomicReference;
import org.json.*;
public final class DeskProbe extends Instrumentation {
  Activity screen;
  Context ctx;
  Object fragment;
  String pkg;
  Bundle args;
  final JSONObject result=new JSONObject(), options=new JSONObject(), item=new JSONObject(), nav=new JSONObject();
  interface Task {void execute() throws Exception;}
  public void onCreate(Bundle arguments){super.onCreate(arguments);args=arguments;start();}
  static Object fn(Object o,String name,Object... args)throws Exception{
    for(Method m:o.getClass().getMethods()){
      if(!m.getName().equals(name)||m.getParameterTypes().length!=args.length)continue;
      try{m.setAccessible(true);return m.invoke(o,args);}catch(IllegalArgumentException wrongType){}
    }
    throw new NoSuchMethodException(o.getClass()+"."+name);
  }
  void main(Task work)throws Exception{
    AtomicReference<Throwable> err=new AtomicReference<>();
    runOnMainSync(()->{try{work.execute();}catch(Throwable e){err.set(e);}});
    if(err.get()!=null)throw new Exception(err.get());
    waitForIdleSync();
  }
  void record(Object group)throws Exception{
    for(int i=0;i<(Integer)fn(group,"getPreferenceCount");i++){
      Object p=fn(group,"getPreference",i);
      String key=(String)fn(p,"getKey");
      if(key!=null)options.put(key,new JSONObject().put("visible",fn(p,"isVisible")).put("enabled",fn(p,"isEnabled")).put("type",p.getClass().getSimpleName()));
      try{fn(p,"getPreferenceCount");record(p);}catch(NoSuchMethodException ignored){}
    }
  }
  Object pref(String key)throws Exception{return fn(fragment,"findPreference",key);}
  Object cfg()throws Exception{
    Class<?> c=ctx.getClassLoader().loadClass("com.limelight.preferences.PreferenceConfiguration");return fn(c.getField("Companion").get(null),"readPreferences",ctx,null);
  }
  Object decoded(String method)throws Exception{return fn(cfg(),"get"+method);}
  int id(String key){return ctx.getResources().getIdentifier(key,"id",pkg);}
  void settle(){SystemClock.sleep(230);waitForIdleSync();}
  void visit(String key,String property,String parent)throws Exception{
    JSONObject row=new JSONObject();item.put(key,row);
    try {
      if(!parent.isEmpty()){main(()->fn(fragment,"openSettingsScreen",parent,key));settle();}
      int[] pos={-1};
      main(()->{
        Object p=pref(key);
        if(p==null){row.put("status","absent");return;}
        if(!(Boolean)fn(p,"isEnabled")){row.put("status","disabled");return;}
        Object list=fn(fragment,"getListView"),ad=fn(list,"getAdapter");
        for(int i=0;i<(Integer)fn(ad,"getItemCount");i++){
          if(key.equals(fn(fn(ad,"getItem",i),"getKey"))){pos[0]=i;break;}
        }
        if(pos[0]<0){row.put("status","not-in-adapter");return;}
        fn(fn(list,"getLayoutManager"),"scrollToPositionWithOffset",pos[0],0);
      });
      if(pos[0]<0)return;
      settle();
      main(()->{
        Object list=fn(fragment,"getListView");
        View v=(View)fn(fn(list,"getLayoutManager"),"findViewByPosition",pos[0]);
        if(v==null||!v.isShown()||!v.isEnabled()||!key.equals(fn(fn(fn(list,"getAdapter"),"getItem",pos[0]),"getKey"))){
          row.put("status","unmounted");return;
        }
        row.put("before",decoded(property));row.put("clicked",v.performClick());
      });
      settle();
      main(()->{
        if(!row.has("clicked"))return;
        boolean saved=ctx.getSharedPreferences(pkg+"_preferences",0).getBoolean(key,row.getBoolean("before"));
        Object after=decoded(property);
        row.put("after",after).put("saved",saved);
        row.put("status",row.getBoolean("clicked") && saved!=row.getBoolean("before")&&Boolean.valueOf(saved).equals(after)?"changed":"mismatch");
      });
    } catch(Exception ex){row.put("status","exception");row.put("error",ex.toString());}
    finally{if(!parent.isEmpty()){main(()->fn(fragment,"closeSettingsScreen"));settle();}}
  }
  void verify(String key,String property)throws Exception{
    JSONObject row=new JSONObject();item.put(key,row);
    main(()->{
      Object p=pref(key);
      if(p==null){row.put("status","absent");return;}
      row.put("config",decoded(property));
      row.put("checked",fn(p,"isChecked"));
      SharedPreferences sp=ctx.getSharedPreferences(pkg+"_preferences",0);
      if(sp.contains(key))row.put("saved",sp.getBoolean(key,false));
    });
  }
  void exercise()throws Exception{
    ctx=getTargetContext();pkg=ctx.getPackageName();
    if(!pkg.equals("dev.androiddesk.client.parity"))throw new SecurityException("non-test target");
    result.put("package",pkg).put("settings",options).put("checks",item).put("navigation",nav);
    Intent open=new Intent().setClassName(pkg,"com.limelight.preferences.StreamSettings").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
    screen=startActivitySync(open);settle();
    main(()->{fragment=fn(fn(screen,"getSupportFragmentManager"),"findFragmentById",id("preference_container"));record(fn(fragment,"getPreferenceScreen"));});
    boolean read="read".equals(args.getString("phase"));
    if(!read){
      main(()->((EditText)screen.findViewById(id("settings_search_input"))).setText("HDR"));
      settle();
      main(()->{
        Object adapter=fn(fn(fragment,"getListView"),"getAdapter");
        JSONArray keys=new JSONArray();
        for(int i=0;i<(Integer)fn(adapter,"getItemCount");i++)keys.put(fn(fn(adapter,"getItem",i),"getKey"));
        nav.put("HDR",keys);
        ((EditText)screen.findViewById(id("settings_search_input"))).setText("");
      });
      settle();
      main(()->fn(fragment,"openSettingsScreen","settings_input",null));settle();
      main(()->{View d=screen.findViewById(id("settings_detail_root"));nav.put("detail",d!=null&&d.isShown());nav.put("close",fn(fragment,"closeSettingsScreen"));});
      settle();
      main(()->{View d=screen.findViewById(id("settings_detail_root"));nav.put("returned",(d==null||!d.isShown())&&((View)fn(fragment,"getListView")).isShown());});
    }
    for(String pair:args.getString("cases","").split(",")){
      if(pair.isEmpty()) continue;
      String[] a=pair.split(":");
      if(read){try{verify(a[0],a[1]);}catch(Exception ex){item.put(a[0],new JSONObject().put("error",ex.toString()));}}else visit(a[0],a[1],a.length>2?a[2]:"");
    }
    main(()->screen.finish());
  }
  public void onStart(){
    Bundle out=new Bundle();int code=Activity.RESULT_OK;
    try{exercise();}
    catch(Throwable e){out.putString("error",android.util.Log.getStackTraceString(e));code=0;}
    try{java.io.FileOutputStream f=getTargetContext().openFileOutput("parity-test.json",0);f.write(result.toString().getBytes("UTF-8"));f.close();}
    catch(Exception e){out.putString("storage",e.toString());code=0;}
    finish(code,out);
  }
}


