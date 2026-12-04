using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        int bindingGroup;
        Vector2 bindingScroll;
        string candidateAction, candidatePath;
        bool resetBindingsPending;
        readonly string[] bindingGroups={"Driving","Camera","Transmission","Car controls","Menus","Radio","H-pattern"};

        void DrawButtonAssignments()
        {
            MenuGroup("BUTTON ASSIGNMENTS", "Choose an action, then press a controller button or move its axis. Escape always cancels capture; keyboard menu controls stay available.");
            if (candidateAction!=null || resetBindingsPending)
            {
                DrawBindingConfirmation();
                return;
            }
            bool interactive=GUI.enabled;
            GUI.enabled=interactive&&candidateAction==null&&!resetBindingsPending&&!Session.Input.Calibrating;
            int nextGroup=ControllerMenuGUI.Toolbar(new Rect(65,385,1265,40),bindingGroup,bindingGroups);
            if(nextGroup!=bindingGroup){bindingGroup=nextGroup;bindingScroll=Vector2.zero;}
            var actions=ControllerBindings.Actions.Where(action=>action.Group==bindingGroups[bindingGroup]).ToArray();
            bindingScroll=ControllerMenuGUI.BeginScrollView(new Rect(65,450,1270,280),bindingScroll,new Rect(0,0,1240,actions.Length*62));
            for(int index=0;index<actions.Length;index++)
            {
                var action=actions[index];float y=index*62;
                Text(10,y+8,560,42,action.Label,body);
                if(ControllerMenuGUI.Button(new Rect(585,y,480,44),ControllerBindings.DisplayPath(Session.Profile,action.Id),button,"bind-"+action.Id))
                {
                    string id=action.Id;bindingMessage="Waiting for "+action.Label+"…";
                    Session.Input.CaptureControl(id,path=>{
                        if(path==null){bindingMessage="Capture cancelled. Existing assignment retained.";return;}
                        candidateAction=id;candidatePath=path;bindingMessage="Review the new assignment.";
                    });
                }
                if(ControllerMenuGUI.Button(new Rect(1080,y,135,44),"CLEAR",button,"clear-"+action.Id))SaveBinding(action.Id,"",false);
            }
            ControllerMenuGUI.EndScrollView();
            GUI.enabled=interactive;
            Text(65,744,1260,40,bindingMessage,small);
            if(Session.Input.Calibrating&&Button(735,795,330,"CANCEL CAPTURE",38)){Session.Input.CancelBinding();bindingMessage="Capture cancelled.";}
            GUI.enabled=interactive&&!Session.Input.Calibrating&&candidateAction==null&&!resetBindingsPending;
            if(Button(65,800,175,"BACK",37)){candidateAction=null;resetBindingsPending=false;BackToParent();}
            if(ControllerMenuGUI.Button(new Rect(1080,800,250,37),"RESET DEFAULTS",button,"reset-bindings"))resetBindingsPending=true;
            GUI.enabled=interactive;
            if(candidateAction!=null||resetBindingsPending)DrawBindingConfirmation();
        }

        void DrawBindingConfirmation()
        {
            // Only the dialog is drawn while reviewing, leaving no underlying
            // list text competing with the assignment or reset explanation.
            InterfaceTheme.Fill(new Rect(175,350,1090,420),InterfaceTheme.Navy);
            Panel(new Rect(175,350,1090,420),ink);
            // Cancel is registered first, giving destructive confirmations a safe
            // default focus. Only this dialog's two actions are interactive.
            if(Button(715,650,475,"CANCEL"))
            {
                controllerMenus.RestoreFocusIdentity(resetBindingsPending?"reset-bindings":"bind-"+candidateAction);
                candidateAction=null;resetBindingsPending=false;bindingMessage="Existing assignments retained.";
                return;
            }
            if(resetBindingsPending)
            {
                Text(210,385,1010,45,"RESTORE CONTROLLER DEFAULTS?",heading);
                Text(210,455,1010,105,"This restores the listed button and stick assignments. Wheel/pedal calibration and H-pattern shifter positions are retained.",body);
                if(Button(210,650,475,"CONFIRM RESET DEFAULTS"))ResetControllerDefaults();
            }
            else
            {
                var conflicts=ControllerBindings.Conflicts(Session.Profile,candidateAction,candidatePath);
                Text(210,385,1010,45,"ASSIGN "+ControllerBindings.Definition(candidateAction).Label.ToUpperInvariant(),heading);
                Text(210,445,1010,55,InputControlLabel(candidatePath),body);
                string explanation=conflicts.Count==0?"No conflicting action in the same control context.":"This control is already used by: "+string.Join(", ",conflicts.Select(action=>action.Label))+". Replacing clears those assignments; their keyboard controls remain available.";
                Text(210,520,1010,100,explanation,body);
                if(Button(210,650,475,conflicts.Count==0?"CONFIRM ASSIGNMENT":"CONFIRM REPLACE CONFLICTS"))SaveBinding(candidateAction,candidatePath,true);
            }
        }

        void SaveBinding(string action,string path,bool replaceConflicts)
        {
            var profile=Session.Profile;
            var previous=profile.controllerBindings==null?null:profile.controllerBindings.Select(item=>item==null?null:new ControllerBindingPreference{action=item.action,path=item.path}).ToList();
            string up=profile.shiftUpPath,down=profile.shiftDownPath,start=profile.engineStartPath;
            var gears=profile.hPatternGearPaths==null?null:(string[])profile.hPatternGearPaths.Clone();
            if(replaceConflicts)foreach(var conflict in ControllerBindings.Conflicts(profile,action,path))ControllerBindings.Set(profile,conflict.Id,"");
            ControllerBindings.Set(profile,action,path);
            if(!profile.Save())
            {profile.controllerBindings=previous;profile.shiftUpPath=up;profile.shiftDownPath=down;profile.engineStartPath=start;profile.hPatternGearPaths=gears;bindingMessage="Could not save. Existing assignments retained.";}
            else bindingMessage="Assignment saved. Reconnect uses the same controller control path.";
            candidateAction=null;
            controllerMenus.RestoreFocusIdentity("bind-"+action);
        }

        void ResetControllerDefaults()
        {
            var profile=Session.Profile;var previous=profile.controllerBindings;
            string up=profile.shiftUpPath,down=profile.shiftDownPath,start=profile.engineStartPath;
            profile.controllerBindings=null;profile.shiftUpPath=profile.shiftDownPath=profile.engineStartPath="";
            if(!profile.Save())
            {profile.controllerBindings=previous;profile.shiftUpPath=up;profile.shiftDownPath=down;profile.engineStartPath=start;bindingMessage="Could not save. Existing assignments retained.";}
            else bindingMessage="Controller defaults restored. Wheel and H-pattern calibration retained.";
            resetBindingsPending=false;
            controllerMenus.RestoreFocusIdentity("reset-bindings");
        }
    }
}
