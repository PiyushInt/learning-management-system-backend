-- Fail closed on drift. This matches the FINAL Prisma SQL migrations, including
-- Submission.student_id ON DELETE RESTRICT (the Prisma schema differs).
DO $$
DECLARE mismatch text;
BEGIN
  WITH expected(table_name, column_name, data_type, nullable) AS (VALUES
    ('User','id','integer',false), ('User','name','text',false),
    ('User','email','text',false), ('User','password_hash','text',false),
    ('User','role','"Role"',false), ('User','created_at','timestamp(3) without time zone',false),
    ('User','updated_at','timestamp(3) without time zone',false),
    ('Course','id','integer',false), ('Course','title','text',false), ('Course','description','text',true),
    ('Course','teacher_id','integer',false), ('Course','created_at','timestamp(3) without time zone',false),
    ('Course','updated_at','timestamp(3) without time zone',false),
    ('Enrollment','student_id','integer',false), ('Enrollment','course_id','integer',false),
    ('Enrollment','enrolled_at','timestamp(3) without time zone',false),
    ('Assignment','id','integer',false), ('Assignment','course_id','integer',false),
    ('Assignment','title','text',false), ('Assignment','description','text',true),
    ('Assignment','due_date','timestamp(3) without time zone',false),
    ('Assignment','created_at','timestamp(3) without time zone',false),
    ('Submission','id','integer',false), ('Submission','assignment_id','integer',false),
    ('Submission','student_id','integer',false), ('Submission','content','text',false),
    ('Submission','grade','double precision',true), ('Submission','status','"SubmissionStatus"',false),
    ('Submission','submitted_at','timestamp(3) without time zone',false)
  ), actual AS (
    SELECT c.relname AS table_name, a.attname AS column_name,
      format_type(a.atttypid,a.atttypmod) AS data_type, NOT a.attnotnull AS nullable
    FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid
    JOIN pg_namespace n ON n.oid=c.relnamespace
    WHERE n.nspname='public' AND c.relname IN ('User','Course','Enrollment','Assignment','Submission')
      AND a.attnum>0 AND NOT a.attisdropped
  ) SELECT string_agg(coalesce(e.table_name,a.table_name)||'.'||coalesce(e.column_name,a.column_name), ', ')
    INTO mismatch FROM expected e FULL JOIN actual a USING(table_name,column_name)
    WHERE e.data_type IS DISTINCT FROM a.data_type OR e.nullable IS DISTINCT FROM a.nullable;
  IF mismatch IS NOT NULL THEN RAISE EXCEPTION 'LMS baseline column mismatch: %', mismatch; END IF;

  IF (SELECT array_agg(e.enumlabel::text ORDER BY e.enumsortorder) FROM pg_enum e
      JOIN pg_type t ON t.oid=e.enumtypid JOIN pg_namespace n ON n.oid=t.typnamespace
      WHERE n.nspname='public' AND t.typname='Role') IS DISTINCT FROM ARRAY['TEACHER','STUDENT']
    OR (SELECT array_agg(e.enumlabel::text ORDER BY e.enumsortorder) FROM pg_enum e
      JOIN pg_type t ON t.oid=e.enumtypid JOIN pg_namespace n ON n.oid=t.typnamespace
      WHERE n.nspname='public' AND t.typname='SubmissionStatus') IS DISTINCT FROM ARRAY['SUBMITTED','GRADED']
  THEN RAISE EXCEPTION 'LMS baseline enum mismatch'; END IF;

  WITH expected(table_name, definition) AS (VALUES
    ('User','PRIMARY KEY (id)'), ('Course','PRIMARY KEY (id)'),
    ('Enrollment','PRIMARY KEY (student_id, course_id)'), ('Assignment','PRIMARY KEY (id)'),
    ('Submission','PRIMARY KEY (id)'),
    ('Course','FOREIGN KEY (teacher_id) REFERENCES "User"(id) ON UPDATE CASCADE ON DELETE RESTRICT'),
    ('Enrollment','FOREIGN KEY (student_id) REFERENCES "User"(id) ON UPDATE CASCADE ON DELETE CASCADE'),
    ('Enrollment','FOREIGN KEY (course_id) REFERENCES "Course"(id) ON UPDATE CASCADE ON DELETE CASCADE'),
    ('Assignment','FOREIGN KEY (course_id) REFERENCES "Course"(id) ON UPDATE CASCADE ON DELETE CASCADE'),
    ('Submission','FOREIGN KEY (assignment_id) REFERENCES "Assignment"(id) ON UPDATE CASCADE ON DELETE CASCADE'),
    ('Submission','FOREIGN KEY (student_id) REFERENCES "User"(id) ON UPDATE CASCADE ON DELETE RESTRICT')
  ), actual AS (
    SELECT c.relname AS table_name, pg_get_constraintdef(k.oid) AS definition
    FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
    WHERE n.nspname='public' AND c.relname IN ('User','Course','Enrollment','Assignment','Submission') AND k.contype IN ('p','f')
  ) SELECT string_agg(coalesce(e.table_name,a.table_name)||': '||coalesce(e.definition,a.definition), '; ')
    INTO mismatch FROM expected e FULL JOIN actual a USING(table_name,definition)
    WHERE e.definition IS NULL OR a.definition IS NULL;
  IF mismatch IS NOT NULL THEN RAISE EXCEPTION 'LMS baseline key mismatch: %. Inspect drift; do not reset the database.', mismatch; END IF;

  IF NOT EXISTS (SELECT FROM pg_indexes WHERE schemaname='public' AND tablename='User'
      AND indexdef LIKE 'CREATE UNIQUE INDEX % ON public."User" USING btree (email)')
    OR NOT EXISTS (SELECT FROM pg_indexes WHERE schemaname='public' AND tablename='Submission'
      AND indexdef LIKE 'CREATE UNIQUE INDEX % ON public."Submission" USING btree (assignment_id, student_id)')
    OR NOT EXISTS (SELECT FROM pg_indexes WHERE schemaname='public' AND tablename='Enrollment'
      AND indexdef LIKE 'CREATE INDEX % ON public."Enrollment" USING btree (course_id)')
  THEN RAISE EXCEPTION 'LMS baseline index mismatch'; END IF;

  IF EXISTS (SELECT FROM (VALUES ('User'),('Course'),('Assignment'),('Submission')) t(name)
      WHERE pg_get_serial_sequence(format('public.%I',name),'id') IS NULL)
  THEN RAISE EXCEPTION 'LMS baseline ID sequence missing'; END IF;
END $$;
