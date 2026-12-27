using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
namespace PrismSnap;

internal sealed partial class App
{
    // Work on offscreen controls. Exercise the same handlers as the visible settings
    // dialogs. The harness never applies login settings or rewrites the active profile.
    void SettingsProof(string root,Window dialog,TabControl tabs,string name)
    {
        if(!Testing||name is not ("preferences" or "recordOptions" or "schedulePanel"))return;
        string original=JsonSerializer.Serialize(P);
        void Check(string id,bool ok,string title)
        {
            File.AppendAllText(Path.Combine(root,"settings-validation.tsv"),$"settings.{name}.{id}\t{(ok?"PASS":"FAIL")}\t{title}\n");
            if(!ok)throw new InvalidDataException(id+" "+title);
        }
        static IEnumerable<Control> Controls(object? c)
        {
            if(c is CheckBox or DatePicker or TextBox or ComboBox or Button or ListBox){yield return (Control)c;yield break;}
            if(c is ContentControl parent){
                foreach(var child in Controls(parent.Content))yield return child;
            }else if(c is Decorator border){
                foreach(var child in Controls(border.Child))yield return child;
            }else if(c is Panel panel){
                foreach(UIElement item in panel.Children)foreach(var child in Controls(item))yield return child;
            }
        }
        static string Fingerprint(Control c)=>c switch{
            DatePicker day=>"D"+day.SelectedDate,TextBox t=>"T"+t.Text,CheckBox ck=>"B"+ck.IsChecked,ComboBox b=>"S"+b.SelectedIndex+"/"+b.Text,
            ListBox list=>"L"+string.Join(";",list.Items.Cast<object>()),_=>""};
        Button? recReset=Controls(dialog.Content).OfType<Button>().FirstOrDefault(b=>b.Content as string==(name=="schedulePanel"?"重置此页":"重置本页"));
        void Reset(){
            if(name=="preferences"){
                if(dialog.Tag is not Func<bool> act||!act())throw new InvalidOperationException("缺少复位操作。");
            }else{
                if(recReset==null)throw new InvalidOperationException("缺少录制选项复位操作。");
                recReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,recReset));
            }
            dialog.UpdateLayout();
        }
        int i=0;
        foreach(TabItem page in tabs.Items)
        {
            tabs.SelectedItem=page;dialog.UpdateLayout();Reset();
            var fields=Controls(page.Content).Where(c=>c is not Button).ToList();
            void Press(string text){
                var b=Controls(page.Content).OfType<Button>().Single(x=>x.Content as string==text);
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
            }
            if(name=="preferences"&&i==4){
                var current=fields.OfType<TextBox>().First();var list=fields.OfType<ListBox>().Single();
                int count=list.Items.Count;current.Text="Example_###";Press("添加当前");Press("添加当前");
                Check("newName",list.Items.Count==count+1,"添加当前模板，重复项不再加入");
                list.SelectedIndex=count;Press("上移");bool moved=list.SelectedIndex==count-1;Press("下移");
                Check("moveName",moved&&list.SelectedIndex==count&&list.SelectedItem as string=="Example_###","先上移后下移，选中同一模板");
                current.Text="Release_###";Press("替换");current.Text="X";list.SelectedIndex=count;Press("使用");
                Check("useName",current.Text=="Release_###"&&Controls(((TabItem)tabs.Items[1]).Content).OfType<TextBox>().Any(x=>x.Text==current.Text),"替换后使用，保存与输出页和文件名页同步");
                Press("移除");Check("removeName",list.Items.Count==count,"移除指定模板");Reset();
            }
            if(name=="schedulePanel"&&i==2){
                var field=fields.OfType<ComboBox>().Single(x=>x.IsEditable);
                int count=field.Items.Count;
                field.Text="Time_###";Press("加入常用模板");Press("加入常用模板");
                Check("addName",field.Items.Count==count+1&&field.Items.Contains("Time_###"),"添加定时模板，重复添加保留一项");
                Press("从列表移除");Check("removeName",field.Items.Count==count&&!field.Items.Contains("Time_###")&&field.Text=="Time_###","移除所选模板仍可继续输入");
                Press("加入常用模板");Reset();Check("resetName",field.Items.Count==count&&!field.Items.Contains("Time_###"),"重置仅恢复原列表");
            }
            var expected=fields.Select(Fingerprint).ToArray();
            foreach(Control item in fields){
                if(item is DatePicker day)day.SelectedDate=DateTime.Today.AddDays(2);
                if(item is TextBox field)field.Text="97";
                if(item is CheckBox box)box.IsChecked=box.IsChecked!=true;
                if(item is ComboBox choice&&choice.Items.Count>1)choice.SelectedIndex=(choice.SelectedIndex+1)%choice.Items.Count;
            }
            int changed=fields.Select(Fingerprint).Where((s,k)=>s!=expected[k]).Count();
            Reset();
            var diff=fields.Select(Fingerprint).Select((s,k)=>s!=expected[k]?k+"="+s+" expected "+expected[k]:"").Where(s=>s!="").ToList();
            Check((i++).ToString(),changed>0&&diff.Count==0,$"{page.Header}，改变 {changed} 项，重置后复核 {fields.Count} 项"+(diff.Count>0?"  "+string.Join(", ",diff):""));
        }
        tabs.SelectedIndex=0;dialog.UpdateLayout();
        var sentinel=Controls(((TabItem)tabs.Items[0]).Content).OfType<TextBox>().First();
        sentinel.Text="1337";tabs.SelectedIndex=tabs.Items.Count-1;Reset();
        Check("separate",sentinel.Text=="1337","重置末页时不会改变首页尚未保存的参数");
        Check("isolated",JsonSerializer.Serialize(P)==original,"直接关闭未应用的设置，当前会话配置保持不变");
    }
}
