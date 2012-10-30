unit uDatastoreStatistics;

interface

type
  TDatastoreStatistics = class
    private
      m_iRecordsProcessed:  Int64;  // All records the datastore has covered
      m_iRecordsAdded:      Int64;  // All records the datastore has added
      m_iRecordsUpdated:    Int64;  // All records the datastore has updated
      m_iRecordsSkipped:    Int64;  // All records the datastore has skipped

      m_iInvnEmptyRows:     Int64;  // All rows of inventory that are empty

      m_iErrorsEncountered: Int64;

      m_TimeStart:          TDateTime;
      m_TimeEnd:            TDateTime;

    public
      { Properties }
      property RecordsProcessed:  Int64 read m_iRecordsProcessed;
      property RecordsAdded:      Int64 read m_iRecordsAdded;
      property RecordsUpdated:    Int64 read m_iRecordsUpdated;
      property RecordsSkipped:    Int64 read m_iRecordsSkipped;

      property InvnEmptyRows:     Int64 read m_iInvnEmptyRows;

      property ErrorsEncountered: Int64 read m_iErrorsEncountered;

      property TimeStart:         TDateTime read m_TimeStart write m_TimeStart;
      property TimeEnd:           TDateTime read m_TimeEnd   write m_TimeEnd;

      { Basic Methods }
      procedure Reset();

      { Simple Statistical Manipulation }
      procedure AddProcessedRecord(iCount: integer = 1);
      procedure AddRecord(iCount: integer = 1);
      procedure AddUpdatedRecord(iCount: integer = 1);
      procedure AddSkippedRecord(iCount: integer = 1);

      procedure AddInvnEmptyRow(iCount: integer = 1);

      procedure AddErrorCount(iCount: integer = 1);
  end;

implementation

procedure TDatastoreStatistics.Reset();
begin
  m_iRecordsProcessed := 0;
  m_iRecordsAdded     := 0;
  m_iRecordsUpdated   := 0;
  m_iRecordsSkipped   := 0;

  m_iInvnEmptyRows    := 0;

  m_iErrorsEncountered := 0;

  m_TimeStart := 0;
  m_TimeEnd   := 0;
end;

procedure TDatastoreStatistics.AddProcessedRecord(iCount: integer = 1);
begin
  m_iRecordsProcessed := m_iRecordsProcessed + iCount;
end;

procedure TDatastoreStatistics.AddRecord(iCount: integer = 1);
begin
  m_iRecordsAdded := m_iRecordsAdded + iCount;
end;

procedure TDatastoreStatistics.AddUpdatedRecord(iCount: integer = 1);
begin
  m_iRecordsUpdated := m_iRecordsUpdated + iCount;
end;

procedure TDatastoreStatistics.AddErrorCount(iCount: integer = 1);
begin
  m_iErrorsEncountered := m_iErrorsEncountered + iCount;
end;

procedure TDatastoreStatistics.AddSkippedRecord(iCount: integer = 1);
begin
  m_iRecordsSkipped := m_iRecordsSkipped + iCount;
end;

procedure TDatastoreStatistics.AddInvnEmptyRow(iCount: integer = 1);
begin
  m_iInvnEmptyRows := m_iInvnEmptyRows + iCount;
end;

end.
