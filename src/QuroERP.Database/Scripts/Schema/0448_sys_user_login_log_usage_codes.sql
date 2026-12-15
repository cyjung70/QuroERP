-- sys_user_login_log: edition, license state and client type of each sign-in event (login.md "에디션·클라이언트 구분 코드",
-- BC-BR-018, BC-BR-019, TASK-CORE-124). Existing rows get the defaults: a Community host is always COMMUNITY / NONE.
--   edition:       COMMUNITY, ENTERPRISE. Decided by the server
--   license_state: NONE, VALID, EXPIRED. Decided by the server
--   client_type:   WEB, API, AI, INTERFACE. The request's optional value, for reference only
-- 적용된 스크립트는 고치지 않는다. 바꿀 것은 새 번호의 스크립트로 추가한다.

ALTER TABLE sys_user_login_log ADD COLUMN edition varchar NOT NULL DEFAULT 'COMMUNITY';
ALTER TABLE sys_user_login_log ADD COLUMN license_state varchar NOT NULL DEFAULT 'NONE';
ALTER TABLE sys_user_login_log ADD COLUMN client_type varchar NOT NULL DEFAULT 'WEB';
