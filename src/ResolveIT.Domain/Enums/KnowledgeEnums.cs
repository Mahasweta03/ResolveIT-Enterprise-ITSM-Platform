namespace ResolveIT.Domain.Enums;

public enum KnowledgeFileType { Pdf, Docx, Txt }
public enum KnowledgeApprovalStatus { Draft, PendingApproval, Approved, Rejected, Archived }
/// <summary>Who can read a document once it is approved. Admins can always read it.</summary>
public enum KnowledgeAccessLevel { AllEmployees, StaffOnly, DepartmentOnly }
public enum DocumentProcessingStatus { Queued, Processing, Completed, Failed }
/// <summary>Whether the text sections are in the vector database.</summary>
public enum VectorIndexingStatus { Pending, Indexed, Failed }
public enum IndexingJobStatus { Queued, Running, Completed, Failed }
/// <summary>What an AI answer can be based on.</summary>
public enum AiSourceType { Document, Incident, Problem, WorkNote }
/// <summary>Who can get an approved problem record in AI answers.</summary>
public enum ProblemSharing { ManagersOnly, AllStaff }
