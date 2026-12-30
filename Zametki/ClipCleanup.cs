namespace Zametki;

internal partial class ClipWindow
{
    bool reviewing;

    bool ConfirmRemoval(string question,long count,long? bytes=null)
    {
        var summary=count==0?"Сейчас ничего не удалится.":$"Будет удалено безвозвратно — {count:N0} зап.";
        if(count>0&&bytes!=null)summary+=" Объём — "+Fragment.Size(bytes.Value)+".";
        if(!Confirm(question+"\n\n"+summary))return false;
        return count==0||Confirm($"Удалить навсегда прямо сейчас?\n\nЗаписей к удалению — {count:N0}. Восстановить их из корзины будет нельзя.",true);
    }

    async Task<bool> ReviewCleanup(FrameworkElement source,string question,
        Func<ClipStore,bool,Cleanup?,Cleanup> change,bool onlyIfDeleting=false)
    {
        if(reviewing||!source.IsVisible)return false;
        var call=Invocation;
        var prefs=P;
        bool Active()=>source.IsVisible&&call==Invocation&&ReferenceEquals(P,prefs)&&!service.Locked&&!P.Private;
        reviewing=true;
        source.IsEnabled=false;
        try{
            HintBar.Text="Проверяю сроки и лимиты…";
            var (plan,stamp)=await service.Run(d=>(change(d,true,null),d.Revision));
            if(!Active())return false;
            if(!onlyIfDeleting||plan.Count>0){
                if(plan.Reviewed>0)question+=$"\nПроверено записей — {plan.Reviewed:N0}. Защищено — {plan.Protected:N0}.";
                if(plan.Blocked)question+="\nЗащищённые записи превышают лимит.";
                if(plan.Count==0&&plan.NextDue>0)question+=$"\nБлижайшая очистка истории по сроку — {Fragment.Date(plan.NextDue):g}.";
                if(!ConfirmRemoval(question,plan.Count,plan.Bytes)||!Active())return false;
            }
            HintBar.Text="Применяю изменения…";
            await service.Work(d=>{
                if(stamp!=d.Revision)throw new ChangedHistoryException();
                change(d,false,plan);
            });
            if(plan.Count>0)Purge();
            return true;
        }catch(ChangedHistoryException){
            Message("История или сроки изменились. Повторите расчёт. Изменения не применены.");
            return false;
        }finally{
            source.IsEnabled=true;
            reviewing=false;
            UpdateKeys();
        }
    }
}
