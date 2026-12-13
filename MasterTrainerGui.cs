using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace YggdraTrainer
{
    internal static class TrainerProgram
    {
        [STAThread] static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MasterTrainerForm(new TrainerEngine()));
        }
    }
    internal sealed class MasterTrainerForm:Form
    {
        static readonly Color Bg=Color.FromArgb(16,24,32),Card=Color.FromArgb(26,39,50),Ink=Color.FromArgb(237,244,247),Muted=Color.FromArgb(168,187,200),Accent=Color.FromArgb(125,223,193);
        readonly TrainerEngine engine;
        readonly Timer timer=new Timer{Interval=600};
        readonly Dictionary<uint,CheckBox> switches=new Dictionary<uint,CheckBox>();
        Label connection,details,replayStatus;
        Button attach,detach,allOff,replay,errorDetails;
        bool syncing,busy,closed;
        string error;
        public MasterTrainerForm(TrainerEngine session)
        {
            engine=session;Text="Yggdra Union — Master Trainer 1.2";BackColor=Bg;ForeColor=Ink;
            Font=new Font("Segoe UI",9.5f);ClientSize=new Size(740,650);MinimumSize=new Size(740,690);
            StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.Dpi;
            Build();timer.Tick+=delegate{RefreshState();};Shown+=delegate{RefreshState();timer.Start();};
            FormClosing+=OnClosing;FormClosed+=delegate{timer.Dispose();};RefreshState();
        }
        void Build()
        {
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(24,18,24,16),ColumnCount=1,RowCount=6,BackColor=Bg};
            foreach(int height in new[]{70,90,188,150,54})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(layout);
            var heading=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            heading.Controls.Add(new Label{Text="Yggdra Union",Font=new Font("Segoe UI",24,FontStyle.Bold),AutoSize=true,Location=new Point(0,0),ForeColor=Ink});
            heading.Controls.Add(new Label{Text="MASTER TRAINER  /  All controls in one place",AutoSize=true,Location=new Point(2,45),ForeColor=Muted});layout.Controls.Add(heading,0,0);
            var state=new Panel{Dock=DockStyle.Fill,BackColor=Card,Padding=new Padding(14,10,14,10),Margin=new Padding(0,0,0,12)};
            connection=new Label{Dock=DockStyle.Top,Height=24,Font=new Font("Segoe UI",11,FontStyle.Bold),ForeColor=Accent};
            details=new Label{Dock=DockStyle.Fill,ForeColor=Muted};state.Controls.Add(details);state.Controls.Add(connection);layout.Controls.Add(state,0,1);
            var options=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
            options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            options.RowStyles.Add(new RowStyle(SizeType.Percent,50));options.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            AddOption(options,0,0,1,"Invincible allies","Protect allied squads during combat.");
            AddOption(options,1,0,2,"One-hit normal attacks","Finish enemies with a regular attack.");
            AddOption(options,0,1,4,"Protect allied morale","Keep allied morale from dropping.");
            AddOption(options,1,1,8,"Reusable cards","Keep selected cards available for later turns.");layout.Controls.Add(options,0,2);
            var scene=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=3,BackColor=Card,Padding=new Padding(14,12,14,10),Margin=new Padding(0,4,0,10)};
            scene.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));scene.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));
            scene.RowStyles.Add(new RowStyle(SizeType.Absolute,28));scene.RowStyles.Add(new RowStyle(SizeType.Absolute,31));scene.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            scene.Controls.Add(new Label{Text="Oasis artwork test",Font=new Font("Segoe UI",12,FontStyle.Bold),ForeColor=Ink,Dock=DockStyle.Fill},0,0);
            var sceneInfo=new Label{Text="Replay an unlocked scene on Battlefield 29.",ForeColor=Muted,Dock=DockStyle.Fill};scene.Controls.Add(sceneInfo,0,1);
            replay=Button("Replay Oasis scene",180,Accent,Bg);replay.Anchor=AnchorStyles.Top|AnchorStyles.Right;scene.Controls.Add(replay,1,0);scene.SetRowSpan(replay,2);
            replay.Click+=delegate{Run(delegate{engine.ReplayOasis();});};
            replayStatus=new Label{Dock=DockStyle.Fill,ForeColor=Muted};scene.Controls.Add(replayStatus,0,2);scene.SetColumnSpan(replayStatus,2);layout.Controls.Add(scene,0,3);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Padding=new Padding(0,6,0,0)};
            attach=Button("Attach to game",150,Accent,Bg);detach=Button("Detach",95,Card,Ink);allOff=Button("All switches off",140,Card,Ink);errorDetails=Button("Error details",120,Bg,Muted);
            attach.Click+=delegate{Run(delegate{engine.Attach();});};detach.Click+=delegate{Run(delegate{engine.Detach();});};allOff.Click+=delegate{Run(delegate{engine.SetOptions(0);});};
            errorDetails.Click+=delegate{if(!String.IsNullOrEmpty(error))MessageBox.Show(this,error,"Trainer details",MessageBoxButtons.OK,MessageBoxIcon.Information);};
            actions.Controls.AddRange(new Control[]{attach,detach,allOff,errorDetails});layout.Controls.Add(actions,0,4);
            layout.Controls.Add(new Label{Text="All options start off. Detach the older trainers before attaching this one.\r\nOasis replay preserves inventory and movement. Finish the replay before closing this window.",Dock=DockStyle.Fill,ForeColor=Muted,Font=new Font("Segoe UI",8.5f)},0,5);
        }
        void AddOption(TableLayoutPanel grid,int col,int row,uint bit,string title,string text)
        {
            var panel=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,BackColor=Card,Padding=new Padding(12,10,10,10),Margin=new Padding(col==0?0:6,0,col==0?6:0,10)};
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,60));
            var labels=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            labels.Controls.Add(new Label{Text=text,Dock=DockStyle.Fill,ForeColor=Muted,Font=new Font("Segoe UI",9)});
            labels.Controls.Add(new Label{Text=title,Dock=DockStyle.Top,Height=25,ForeColor=Ink,Font=new Font("Segoe UI",10.3f,FontStyle.Bold)});
            var toggle=new CheckBox{Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,Text="OFF",TextAlign=ContentAlignment.MiddleCenter,Anchor=AnchorStyles.None,Size=new Size(56,34),ForeColor=Muted,BackColor=Bg,AccessibleName=title,AccessibleDescription=text};
            toggle.CheckedChanged+=delegate{if(syncing||busy)return;uint desired=0;foreach(var pair in switches)if(pair.Value.Checked)desired|=pair.Key;Run(delegate{engine.SetOptions(desired);});};
            switches.Add(bit,toggle);panel.Controls.Add(labels,0,0);panel.Controls.Add(toggle,1,0);grid.Controls.Add(panel,col,row);
        }
        static Button Button(string text,int width,Color bg,Color fg)
        {
            var b=new Button{Text=text,Width=width,Height=36,FlatStyle=FlatStyle.Flat,BackColor=bg,ForeColor=fg,Margin=new Padding(0,0,9,0),UseVisualStyleBackColor=false};b.FlatAppearance.BorderSize=0;return b;
        }
        void Run(Action action)
        {
            if(busy)return;busy=true;
            try{action();error=null;}catch(Exception e){error=e.Message;}
            finally{busy=false;RefreshState();}
        }
        void RefreshState()
        {
            if(busy||closed)return;
            try
            {
                bool connected=engine.IsAttached;uint opts=engine.Options;
                syncing=true;
                foreach(var pair in switches){var box=pair.Value;box.Checked=(opts&pair.Key)!=0;box.Text=box.Checked?"ON":"OFF";box.BackColor=box.Checked?Accent:Bg;box.ForeColor=box.Checked?Bg:Muted;box.Enabled=connected;}
                syncing=false;
                // Let the command report its current blocking condition when
                // attached, instead of silently ignoring a disabled button.
                // ReplayOasis revalidates every condition before any write.
                attach.Enabled=!connected;detach.Enabled=allOff.Enabled=connected;replay.Enabled=connected;
                connection.Text=error!=null?"Attention needed":connected?"Attached to game":"Not attached";
                connection.ForeColor=error!=null?Color.FromArgb(255,160,151):connected?Accent:Muted;
                details.Text=error??engine.StatusText;replayStatus.Text=engine.ReplayReadiness();errorDetails.Visible=error!=null;
            }
            catch(Exception e){syncing=false;error=e.Message;connection.Text="Status unavailable";details.Text=error;replay.Enabled=false;errorDetails.Visible=true;}
        }
        void OnClosing(object sender,FormClosingEventArgs e)
        {
            if(busy){e.Cancel=true;return;}
            try{engine.Detach();engine.Dispose();closed=true;timer.Stop();}
            catch(Exception ex){e.Cancel=true;error="Cleanup is not complete. "+ex.Message;RefreshState();}
        }
    }
}
