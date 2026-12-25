namespace ResolveIT.Domain.Enums;

public enum IncidentPriority { P1Critical = 1, P2High = 2, P3Medium = 3, P4Low = 4, P5Planning = 5 }
public enum IncidentStatus { New, Assigned, InProgress, Pending, Resolved, Closed, Reopened }
public enum ProblemStatus { Identified, Investigating, KnownError, Resolved, Closed }
public enum ChangeStatus { Draft, Submitted, Approved, Rejected, Scheduled, InProgress, Completed, Cancelled }
