BEGIN;

DO $test$
DECLARE
    account_id uuid := gen_random_uuid();
    project_id uuid := gen_random_uuid();
    other_project_id uuid := gen_random_uuid();
    member_id uuid := gen_random_uuid();
    other_member_id uuid := gen_random_uuid();
    ticket_id uuid := gen_random_uuid();
    submission_id uuid := gen_random_uuid();
    attachment_id uuid := gen_random_uuid();
    violated text;
BEGIN
    INSERT INTO "Accounts" ("Id", "Username", "FullName", "Email")
    VALUES (account_id, 'schema-' || account_id, 'Schema demo', account_id || '@example.test');

    INSERT INTO "Projects"
        ("Id", "Name", "NameKey", "SoftwareVersion", "GitRemoteUrl", "LeaderMembershipId",
         "CreatedAt", "NextTicketNumber", "Version")
    VALUES
        (project_id, 'Schema demo', project_id::text, '1.0', 'https://example.test/demo',
         member_id, now(), 2, 1),
        (other_project_id, 'Other project', other_project_id::text, '1.0', 'https://example.test/other',
         other_member_id, now(), 1, 1);

    INSERT INTO "Memberships" ("Id", "ProjectId", "UserId", "Roles", "JoinedAt")
    VALUES (member_id, project_id, account_id, ARRAY[1, 2], now()),
           (other_member_id, other_project_id, account_id, ARRAY[1], now());

    INSERT INTO "Tickets"
        ("Id", "ProjectId", "Number", "Title", "TitleSearch", "Steps", "Actual", "Expected",
         "FoundVersion", "Priority", "Status", "ReporterId", "AssigneeMembershipId", "CreatedAt", "Version")
    VALUES (ticket_id, project_id, 1, 'Example bug', 'EXAMPLE BUG', 'Open the page', 'Error', 'Loaded',
            '1.0', 1, 2, account_id, member_id, now(), 1);

    INSERT INTO "Submissions"
        ("Id", "TicketId", "ProjectId", "AuthorId", "AttemptNo", "SubmittedAt", "Kind", "Reason", "State")
    VALUES (submission_id, ticket_id, project_id, account_id, 1, now(), 1, 'Expected behavior', 0);

    INSERT INTO "Attachments" ("Id", "TicketId", "UploadedById", "FileName", "MediaType", "ByteSize")
    VALUES (attachment_id, ticket_id, account_id, 'sample.log', 'text/plain', 3);

    INSERT INTO "AttachmentContents" ("Id", "Bytes")
    VALUES (attachment_id, convert_to('log', 'UTF8'));

    -- Run deferred checks now so the test observes failures before rolling back its fixture.
    SET CONSTRAINTS ALL IMMEDIATE;
    RAISE NOTICE 'OK: valid project, membership, ticket, submission and attachment';

    BEGIN
        UPDATE "Tickets" SET "AssigneeMembershipId" = other_member_id WHERE "Id" = ticket_id;
        RAISE EXCEPTION 'A membership from a different project was accepted';
    EXCEPTION WHEN foreign_key_violation THEN
        GET STACKED DIAGNOSTICS violated = CONSTRAINT_NAME;
        IF violated <> 'FK_Tickets_Memberships_ProjectId_AssigneeMembershipId' THEN RAISE; END IF;
        RAISE NOTICE 'OK: assignee from another project rejected';
    END;

    BEGIN
        INSERT INTO "Submissions"
            ("Id", "TicketId", "ProjectId", "AuthorId", "AttemptNo", "SubmittedAt", "Kind", "Reason", "State")
        VALUES (gen_random_uuid(), ticket_id, project_id, account_id, 2, now(), 1, 'Second attempt', 0);
        RAISE EXCEPTION 'A second pending submission was accepted';
    EXCEPTION WHEN unique_violation THEN
        GET STACKED DIAGNOSTICS violated = CONSTRAINT_NAME;
        IF violated <> 'IX_Submissions_TicketId' THEN RAISE; END IF;
        RAISE NOTICE 'OK: second pending submission rejected';
    END;

    BEGIN
        UPDATE "Attachments" SET "TicketId" = NULL WHERE "Id" = attachment_id;
        RAISE EXCEPTION 'An attachment without an owner was accepted';
    EXCEPTION WHEN check_violation THEN
        GET STACKED DIAGNOSTICS violated = CONSTRAINT_NAME;
        IF violated <> 'CK_Attachment_OneOwner' THEN RAISE; END IF;
        RAISE NOTICE 'OK: attachment without an owner rejected';
    END;

    BEGIN
        UPDATE "Attachments" SET "SubmissionId" = submission_id WHERE "Id" = attachment_id;
        RAISE EXCEPTION 'An attachment with two owners was accepted';
    EXCEPTION WHEN check_violation THEN
        GET STACKED DIAGNOSTICS violated = CONSTRAINT_NAME;
        IF violated <> 'CK_Attachment_OneOwner' THEN RAISE; END IF;
        RAISE NOTICE 'OK: attachment with two owners rejected';
    END;
END;
$test$;

ROLLBACK;
