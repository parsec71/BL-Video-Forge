using BLVideoForge.Localization;
namespace BLVideoForge;
internal sealed class ToolSetup : Form {
 static readonly string Root=AppContext.BaseDirectory, Config=Path.Combine(Root,"tools.txt");
 static readonly string[] Names={"ffmpeg.exe","ffprobe.exe","mpv.exe"};
 internal static bool Saved;
 internal static string[] Paths()=>File.Exists(Config)?File.ReadAllLines(Config):new[]{Path.Combine(Root,Names[0]),Path.Combine(Root,Names[1]),Path.Combine(Root,"mpv",Names[2])};
 internal static bool Valid(string[] p)=>p.Length==3&&Enumerable.Range(0,3).All(i=>p[i].Length>3&&p[i][1]==':'&&p[i][2]=='\\'&&string.Equals(Path.GetFileName(p[i]),Names[i],StringComparison.OrdinalIgnoreCase)&&File.Exists(p[i]));
 internal static bool Ready()=>Valid(Paths());
 internal ToolSetup(){
 Text="BL Video Forge • Tools / Программы";ClientSize=new Size(660,224);StartPosition=FormStartPosition.CenterScreen;
 var paths=Paths();var inputs=new TextBox[3];
 var tip=new Label{Left=12,Top=12,Width=636,Height=38,Text="Укажите доверенные программы. Ссылки в README.ru.md.\nSelect trusted executables. See README.md for download links."};Controls.Add(tip);
 for(int n=0;n<3;n++){
 int i=n,y=56+i*38;
 Controls.Add(new Label{Text=Names[i],Left=12,Top=y+4,Width=92});
 inputs[i]=new TextBox{Text=paths.ElementAtOrDefault(i)??"",Left=107,Top=y,Width=475};Controls.Add(inputs[i]);
 var pick=new Button{Left=588,Top=y-1,Width=58,Text="…"};
 pick.Click+=(_,_)=>{using var dialog=new OpenFileDialog{Filter=Names[i]+"|"+Names[i]};if(dialog.ShowDialog(this)==DialogResult.OK)inputs[i].Text=dialog.FileName;};Controls.Add(pick);}
 var save=new Button{Text="Сохранить / Save",Width=169,Height=32,Left=479,Top=177};Controls.Add(save);
 save.Click+=(_,_)=>{try{var p=inputs.Select(x=>x.Text.Trim()).ToArray();if(!Valid(p)){tip.Text="Проверьте пути / Check all three paths";return;}
 File.WriteAllLines(Config,p);Saved=true;Close();}catch(Exception e){tip.Text=e.Message;}};
 }
}
