using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;

namespace WinFormsDemo
{
    public class Account
    {
        public int Id { get; set; }
        public string LoginName { get; set; }
        public string Password { get; set; }
        public bool Locked { get; set; }
        public DateTime? LastLoginAt { get; set; }
    }

    public class UserService
    {
        private const string ConnStr = "Server=127.0.0.1;Database=his;User Id=sa;Password=123456;";

        public Account FindByLoginName(string loginName)
        {
            string sql = "SELECT id, login_name, password, locked FROM sys_user WHERE login_name = @name AND deleted = 0";
            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@name", loginName);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return new Account
                    {
                        Id = Convert.ToInt32(reader["id"]),
                        LoginName = reader["login_name"].ToString(),
                        Password = reader["password"].ToString(),
                        Locked = Convert.ToBoolean(reader["locked"])
                    };
                }
            }
        }

        public void LockAccount(int id)
        {
            string sql = "UPDATE sys_user SET locked = 1, lock_time = GETDATE() WHERE id = @id";
            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@id", id);
                conn.Open();
                cmd.ExecuteNonQuery();
            }
        }

        public void UpdateLastLogin(int id, DateTime time)
        {
            string sql = "UPDATE sys_user SET last_login_at = @t WHERE id = @id";
            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@t", time);
                cmd.Parameters.AddWithValue("@id", id);
                conn.Open();
                cmd.ExecuteNonQuery();
            }
        }

        public void UnlockAccount(int id)
        {
            string sql = "UPDATE sys_user SET locked = 0, lock_time = NULL WHERE id = @id";
            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@id", id);
                conn.Open();
                cmd.ExecuteNonQuery();
            }
        }

        public List<Account> QueryLocked(int days)
        {
            // 典型的遗留写法：TOP、dbo 前缀、N''、ISNULL、DATEADD、WITH (NOLOCK) 全在一条里
            string sql = "SELECT TOP 100 u.id, u.login_name, ISNULL(u.real_name, N'未知') AS real_name, " +
                         "u.lock_time, u.fail_count FROM [dbo].[sys_user] u WITH (NOLOCK) " +
                         "WHERE u.locked = 1 AND u.lock_time >= DATEADD(day, -30, GETDATE()) " +
                         "ORDER BY u.lock_time DESC";
            var list = new List<Account>();
            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new Account
                        {
                            Id = Convert.ToInt32(reader["id"]),
                            LoginName = reader["login_name"].ToString()
                        });
                    }
                }
            }
            return list;
        }

        public int CountLockedToday()
        {
            // CONVERT(varchar(10), x, 120) 是 SQL Server 特有的按天比较写法
            string sql = "SELECT COUNT(1) FROM sys_user WHERE CONVERT(varchar(10), lock_time, 120) = CONVERT(varchar(10), GETDATE(), 120) AND ISNULL(fail_count, 0) >= 3";
            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                conn.Open();
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }
    }
}