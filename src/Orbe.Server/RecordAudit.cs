namespace Orbe.Server;

public sealed class RecordAudit
{
 public Guid Id {get;set;}=Guid.NewGuid();
 public int BusinessId {get;set;}
 public string RecordId {get;set;}="";
 public string Action {get;set;}="";
 public string ActorId {get;set;}="";
 public string Fields {get;set;}="";
 public DateTimeOffset OccurredAt {get;set;}

 internal static void Add(OrbeDb db,Actor actor,DateTimeOffset now,string recordId,string action,string fields)
 {
  db.RecordAudits.Add(new(){BusinessId=db.BusinessId,RecordId=recordId,Action=action,ActorId=actor.Id,Fields=fields,OccurredAt=now});
 }
}
