using System.Collections.Generic;
using System.Data.SqlClient;

namespace WebApiDemo.Controllers
{
    public class PatientRepository
    {
        private const string ConnStr = "Server=127.0.0.1;Database=his;User Id=sa;Password=123456;";

        public List<PatientDto> Search(string keyword)
        {
            string sql = "SELECT id, name, id_card, phone FROM patient WHERE name LIKE @kw ORDER BY id DESC";
            var list = new List<PatientDto>();

            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@kw", "%" + (keyword ?? "") + "%");
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new PatientDto
                        {
                            Id = (int)reader["id"],
                            Name = reader["name"].ToString(),
                            IdCard = reader["id_card"].ToString(),
                            Phone = reader["phone"].ToString()
                        });
                    }
                }
            }
            return list;
        }

        public PatientDto FindById(int id)
        {
            string sql = "SELECT id, name, id_card, phone FROM patient WHERE id = @id";
            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@id", id);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return new PatientDto
                    {
                        Id = (int)reader["id"],
                        Name = reader["name"].ToString()
                    };
                }
            }
        }

        public int Insert(PatientDto dto)
        {
            string sql = "INSERT INTO patient (name, id_card, phone) VALUES (@name, @idCard, @phone); SELECT CAST(SCOPE_IDENTITY() AS INT);";
            using (var conn = new SqlConnection(ConnStr))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@name", dto.Name);
                cmd.Parameters.AddWithValue("@idCard", dto.IdCard);
                cmd.Parameters.AddWithValue("@phone", dto.Phone);
                conn.Open();
                return (int)cmd.ExecuteScalar();
            }
        }
    }
}