# ResolveIT ERD

```mermaid
erDiagram
    APPLICATIONUSERS ||--o{ INCIDENTS : creates
    APPLICATIONUSERS }o--o| TEAMS : member
    TEAMS ||--o{ INCIDENTS : owns
    INCIDENTS ||--|| INCIDENTSLAS : has
    INCIDENTS ||--o{ INCIDENTCOMMENTS : contains
    INCIDENTS ||--o{ INCIDENTHISTORY : audited_by
    PROBLEMRECORDS ||--o{ PROBLEMINCIDENTLINKS : links
    INCIDENTS ||--o{ PROBLEMINCIDENTLINKS : linked_to
    CHANGEREQUESTS ||--o{ CHANGEAPPROVALS : approved_by
    SLAPOLICIES ||--o{ INCIDENTS : applies_by_priority
```

## Key relationships

- An incident belongs to one creator and optionally one team and engineer.
- Incident SLA is a one-to-one relationship with independent response and resolution deadlines.
- Comments and history are incident-owned records.
- Problems can link to many incidents; each incident can belong to problem records.
- Change requests can have multiple approval decisions.
- Ticket numbers are allocated through `TicketSequences.NextNumber` inside a transaction.
